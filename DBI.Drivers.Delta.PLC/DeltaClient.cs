using DBI.Drivers.Delta.PLC.Converters;
using DBI.Drivers.Delta.PLC.Interfaces;
using DBI.Drivers.Modbus.TCP;
using DBI.Drivers.Modbus.ASCII;
using DBI.Drivers.Modbus.RTU;
using DBI.Drivers.Modbus.Comm;
using System;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DBI.Drivers.Delta.PLC
{
    /// <summary>
    /// Client giao tiếp với PLC Delta qua Modbus TCP, ASCII hoặc RTU.
    /// Thread-safe: mọi truy cập _master được bảo vệ bởi SemaphoreSlim.
    /// </summary>
    public class DeltaClient : IDeltaClient
    {
        private readonly SemaphoreSlim _masterLock = new SemaphoreSlim(1, 1);
        private readonly IUnifiedModbusMaster _master;
        private readonly byte _slaveId;
        private readonly DeltaConnectionType _connectionType;

        public bool AutoReconnect    { get; set; } = false;
        public int  ReconnectInterval { get; set; } = 5000;
        public int  MaxRetry          { get; set; } = -1;

        private CancellationTokenSource? _ctsReconnect;
        private Task? _reconnectTask;
        private readonly object _reconnectLock = new object();
        private bool _disposed = false;

        /// <summary>
        /// Constructor chính: TCP dùng ip+port, ASCII/RTU dùng portName+baud với 8N1 mặc định.
        /// </summary>
        public DeltaClient(string ipOrPort, int portOrBaud, DeltaConnectionType type, byte slaveId = 1)
        {
            _slaveId = slaveId;
            _connectionType = type;

            switch (type)
            {
                case DeltaConnectionType.TcpDVP:
                case DeltaConnectionType.TcpAS:
                    _master = new ModbusTCPMaster(ipOrPort, portOrBaud);
                    break;
                case DeltaConnectionType.Ascii:
                    _master = new ModbusASCIIMaster(ipOrPort, portOrBaud, 8, StopBits.One, Parity.None);
                    break;
                case DeltaConnectionType.Rtu:
                    _master = new ModbusRTUMaster(ipOrPort, portOrBaud);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported connection type: {type}");
            }
        }

        /// <summary>
        /// Constructor cho RTU/ASCII với cấu hình serial đầy đủ.
        /// </summary>
        public DeltaClient(string portName, int baudRate, DeltaConnectionType type,
                           int dataBits, StopBits stopBits, Parity parity,
                           byte slaveId = 1)
        {
            if (type != DeltaConnectionType.Rtu && type != DeltaConnectionType.Ascii)
                throw new ArgumentException(
                    "Constructor này chỉ dành cho RTU và ASCII", nameof(type));

            _slaveId = slaveId;
            _connectionType = type;

            _master = type == DeltaConnectionType.Rtu
                ? (IUnifiedModbusMaster)new ModbusRTUMaster(portName, baudRate, dataBits, stopBits, parity)
                : new ModbusASCIIMaster(portName, baudRate, dataBits, stopBits, parity);
        }

        // ====== Validation ======

        private static void ValidateRegisterCount(int count, string paramName = "count")
        {
            if (count <= 0)
                throw new ArgumentOutOfRangeException(paramName, count, "count phải > 0");
            if (count > 125)
                throw new ArgumentOutOfRangeException(paramName, count,
                    "count vượt quá giới hạn Modbus (tối đa 125 registers per request)");
        }

        /// <summary>
        /// Double-word helpers request count*2 registers, so the word count is
        /// limited to 62 (124 registers) instead of the 125-register word limit.
        /// </summary>
        private static void ValidateRegisterPairCount(int count, string paramName = "count")
        {
            if (count <= 0)
                throw new ArgumentOutOfRangeException(paramName, count, "count phải > 0");
            if ((long)count * 2 > 125)
                throw new ArgumentOutOfRangeException(paramName, count,
                    "count vượt quá giới hạn Modbus (count*2 phải ≤ 125 registers per request)");
        }

        private static void ValidateCoilCount(int count, string paramName = "count")
        {
            if (count <= 0)
                throw new ArgumentOutOfRangeException(paramName, count, "count phải > 0");
            if (count > 2000)
                throw new ArgumentOutOfRangeException(paramName, count,
                    "count vượt quá giới hạn Modbus (tối đa 2000 coils per request)");
        }

        private static void ValidateRegisterIndex(int index, string paramName = "start")
        {
            if (index < 0)
                throw new ArgumentOutOfRangeException(paramName, index, "index phải ≥ 0");
        }

        // ====== Connection ======

        public void Connect()
        {
            try
            {
                _masterLock.Wait();
                try { _master.Connect(); }
                finally { _masterLock.Release(); }
            }
            catch
            {
                if (AutoReconnect)
                    StartReconnectLoop();
                else
                    throw;
            }
        }

        public void Disconnect()
        {
            lock (_reconnectLock)
                _ctsReconnect?.Cancel();

            _masterLock.Wait();
            try { _master.Disconnect(); }
            finally { _masterLock.Release(); }
        }

        public bool IsConnected => _master.IsConnected;

        public void StartReconnectLoop()
        {
            lock (_reconnectLock)
            {
                _ctsReconnect?.Cancel();
                _ctsReconnect = new CancellationTokenSource();
                var token = _ctsReconnect.Token;

                _reconnectTask = Task.Run(async () =>
                {
                    int retry = 0;
                    while (!token.IsCancellationRequested)
                    {
                        try
                        {
                            await _masterLock.WaitAsync(token);
                            try
                            {
                                _master.Connect();
                                if (_master.IsConnected) return;
                            }
                            finally { _masterLock.Release(); }
                        }
                        catch (OperationCanceledException) { return; }
                        catch
                        {
                            retry++;
                            if (MaxRetry != -1 && retry >= MaxRetry) return;
                        }

                        try { await Task.Delay(ReconnectInterval, token); }
                        catch (OperationCanceledException) { return; }
                    }
                }, token);
            }
        }

        // ====== D Register (Word) ======

        public short[] ReadD(int start, int count)
        {
            ValidateRegisterIndex(start);
            ValidateRegisterCount(count);
            ushort addr = DeltaAddressMap.GetDAddress(start, _connectionType);
            _masterLock.Wait();
            try
            {
                var raw = _master.ReadHoldingRegisters(_slaveId, addr, (ushort)count);
                return raw.Select(r => unchecked((short)r)).ToArray();
            }
            finally { _masterLock.Release(); }
        }

        public void WriteD(int start, short[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start);
            ValidateRegisterCount(values.Length);
            ushort addr = DeltaAddressMap.GetDAddress(start, _connectionType);
            ushort[] raw = values.Select(v => unchecked((ushort)v)).ToArray();
            _masterLock.Wait();
            try { _master.WriteMultipleRegisters(_slaveId, addr, raw); }
            finally { _masterLock.Release(); }
        }

        // ====== Double Word (Int32) ======

        public int ReadDInt(int start)
        {
            ValidateRegisterIndex(start);
            _masterLock.Wait();
            try
            {
                var raw = _master.ReadHoldingRegisters(_slaveId, DeltaAddressMap.GetDAddress(start, _connectionType), 2);
                return DoubleWordConverter.ToInt32(raw[0], raw[1]);
            }
            finally { _masterLock.Release(); }
        }

        public int[] ReadDIntArray(int start, int count)
        {
            ValidateRegisterIndex(start);
            ValidateRegisterPairCount(count);
            ushort addr = DeltaAddressMap.GetDAddress(start, _connectionType);
            _masterLock.Wait();
            try
            {
                var raw = _master.ReadHoldingRegisters(_slaveId, addr, (ushort)(count * 2));
                int[] result = new int[count];
                for (int i = 0; i < count; i++)
                    result[i] = DoubleWordConverter.ToInt32(raw[2 * i], raw[2 * i + 1]);
                return result;
            }
            finally { _masterLock.Release(); }
        }

        public void WriteDInt(int start, int value)
        {
            ValidateRegisterIndex(start);
            var (low, high) = DoubleWordConverter.FromInt32(value);
            _masterLock.Wait();
            try
            {
                _master.WriteMultipleRegisters(_slaveId,
                    DeltaAddressMap.GetDAddress(start, _connectionType), new ushort[] { low, high });
            }
            finally { _masterLock.Release(); }
        }

        public void WriteDIntArray(int start, int[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start);
            ValidateRegisterPairCount(values.Length);
            ushort[] raw = new ushort[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                var (low, high) = DoubleWordConverter.FromInt32(values[i]);
                raw[2 * i] = low; raw[2 * i + 1] = high;
            }
            _masterLock.Wait();
            try { _master.WriteMultipleRegisters(_slaveId, DeltaAddressMap.GetDAddress(start, _connectionType), raw); }
            finally { _masterLock.Release(); }
        }

        // ====== Float (REAL) ======

        public float ReadFloat(int start)
        {
            ValidateRegisterIndex(start);
            _masterLock.Wait();
            try
            {
                var raw = _master.ReadHoldingRegisters(_slaveId, DeltaAddressMap.GetDAddress(start, _connectionType), 2);
                return FloatConverter.ToFloat(raw[0], raw[1]);
            }
            finally { _masterLock.Release(); }
        }

        public float[] ReadFloatArray(int start, int count)
        {
            ValidateRegisterIndex(start);
            ValidateRegisterPairCount(count);
            _masterLock.Wait();
            try
            {
                var raw = _master.ReadHoldingRegisters(_slaveId,
                    DeltaAddressMap.GetDAddress(start, _connectionType), (ushort)(count * 2));
                float[] result = new float[count];
                for (int i = 0; i < count; i++)
                    result[i] = FloatConverter.ToFloat(raw[2 * i], raw[2 * i + 1]);
                return result;
            }
            finally { _masterLock.Release(); }
        }

        public void WriteFloat(int start, float value)
        {
            ValidateRegisterIndex(start);
            var (low, high) = FloatConverter.FromFloat(value);
            _masterLock.Wait();
            try
            {
                _master.WriteMultipleRegisters(_slaveId,
                    DeltaAddressMap.GetDAddress(start, _connectionType), new ushort[] { low, high });
            }
            finally { _masterLock.Release(); }
        }

        public void WriteFloatArray(int start, float[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start);
            ValidateRegisterPairCount(values.Length);
            ushort[] raw = new ushort[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                var (low, high) = FloatConverter.FromFloat(values[i]);
                raw[2 * i] = low; raw[2 * i + 1] = high;
            }
            _masterLock.Wait();
            try
            {
                _master.WriteMultipleRegisters(_slaveId,
                    DeltaAddressMap.GetDAddress(start, _connectionType), raw);
            }
            finally { _masterLock.Release(); }
        }

        // ====== Coil (M, X, Y, S) ======

        public bool[] ReadM(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateCoilCount(count);
            ushort addr = DeltaAddressMap.GetMAddress(start, _connectionType);
            _masterLock.Wait();
            try { return _master.ReadCoils(_slaveId, addr, (ushort)count); }
            finally { _masterLock.Release(); }
        }

        public void WriteM(int start, bool[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start); ValidateCoilCount(values.Length);
            ushort addr = DeltaAddressMap.GetMAddress(start, _connectionType);
            _masterLock.Wait();
            try { _master.WriteMultipleCoils(_slaveId, addr, values); }
            finally { _masterLock.Release(); }
        }

        public bool[] ReadX(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateCoilCount(count);
            ushort addr = DeltaAddressMap.GetXAddress(start, _connectionType);
            _masterLock.Wait();
            try { return _master.ReadDiscreteInputs(_slaveId, addr, (ushort)count); }
            finally { _masterLock.Release(); }
        }

        public bool[] ReadY(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateCoilCount(count);
            ushort addr = DeltaAddressMap.GetYAddress(start, _connectionType);
            _masterLock.Wait();
            try { return _master.ReadCoils(_slaveId, addr, (ushort)count); }
            finally { _masterLock.Release(); }
        }

        public void WriteY(int start, bool[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start); ValidateCoilCount(values.Length);
            ushort addr = DeltaAddressMap.GetYAddress(start, _connectionType);
            _masterLock.Wait();
            try { _master.WriteMultipleCoils(_slaveId, addr, values); }
            finally { _masterLock.Release(); }
        }

        public bool[] ReadS(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateCoilCount(count);
            ushort addr = DeltaAddressMap.GetSAddress(start, _connectionType);
            _masterLock.Wait();
            try { return _master.ReadCoils(_slaveId, addr, (ushort)count); }
            finally { _masterLock.Release(); }
        }

        public void WriteS(int start, bool[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start); ValidateCoilCount(values.Length);
            ushort addr = DeltaAddressMap.GetSAddress(start, _connectionType);
            _masterLock.Wait();
            try { _master.WriteMultipleCoils(_slaveId, addr, values); }
            finally { _masterLock.Release(); }
        }

        // ====== Counter (C) ======

        public short[] ReadC(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateRegisterCount(count);
            ushort addr = DeltaAddressMap.GetCAddress(start, _connectionType);
            _masterLock.Wait();
            try
            {
                var raw = _master.ReadHoldingRegisters(_slaveId, addr, (ushort)count);
                return raw.Select(r => unchecked((short)r)).ToArray();
            }
            finally { _masterLock.Release(); }
        }

        public void WriteC(int start, short[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start); ValidateRegisterCount(values.Length);
            ushort addr = DeltaAddressMap.GetCAddress(start, _connectionType);
            ushort[] raw = values.Select(v => unchecked((ushort)v)).ToArray();
            _masterLock.Wait();
            try { _master.WriteMultipleRegisters(_slaveId, addr, raw); }
            finally { _masterLock.Release(); }
        }

        public bool[] ReadCStatus(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateCoilCount(count);
            ushort addr = DeltaAddressMap.GetCAddress(start, _connectionType);
            _masterLock.Wait();
            try { return _master.ReadCoils(_slaveId, addr, (ushort)count); }
            finally { _masterLock.Release(); }
        }

        // ====== Timer (T) ======

        public short[] ReadT(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateRegisterCount(count);
            ushort addr = DeltaAddressMap.GetTAddress(start, _connectionType);
            _masterLock.Wait();
            try
            {
                var raw = _master.ReadHoldingRegisters(_slaveId, addr, (ushort)count);
                return raw.Select(r => unchecked((short)r)).ToArray();
            }
            finally { _masterLock.Release(); }
        }

        public void WriteT(int start, short[] values)
        {
            if (values == null || values.Length == 0) throw new ArgumentException("values không được rỗng");
            ValidateRegisterIndex(start); ValidateRegisterCount(values.Length);
            ushort addr = DeltaAddressMap.GetTAddress(start, _connectionType);
            ushort[] raw = values.Select(v => unchecked((ushort)v)).ToArray();
            _masterLock.Wait();
            try { _master.WriteMultipleRegisters(_slaveId, addr, raw); }
            finally { _masterLock.Release(); }
        }

        public bool[] ReadTStatus(int start, int count)
        {
            ValidateRegisterIndex(start); ValidateCoilCount(count);
            ushort addr = DeltaAddressMap.GetTAddress(start, _connectionType);
            _masterLock.Wait();
            try { return _master.ReadCoils(_slaveId, addr, (ushort)count); }
            finally { _masterLock.Release(); }
        }

        // ====== BCD ======

        public int ReadBCD(int dRegister)
        {
            ValidateRegisterIndex(dRegister, nameof(dRegister));
            _masterLock.Wait();
            try
            {
                var word = _master.ReadHoldingRegisters(_slaveId,
                    DeltaAddressMap.GetDAddress(dRegister, _connectionType), 1)[0];
                return BcdConverter.ToInt(word);
            }
            finally { _masterLock.Release(); }
        }

        public void WriteBCD(int dRegister, int value)
        {
            ValidateRegisterIndex(dRegister, nameof(dRegister));
            ushort word = BcdConverter.FromInt(value);
            _masterLock.Wait();
            try
            {
                _master.WriteSingleRegister(_slaveId,
                    DeltaAddressMap.GetDAddress(dRegister, _connectionType), word);
            }
            finally { _masterLock.Release(); }
        }

        // ====== Generic API ======

        public object Read(string address, int count = 1)
        {
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("Address không được null hoặc rỗng", nameof(address));

            string area  = new string(address.TakeWhile(char.IsLetter).ToArray()).ToUpper();
            int    index = int.Parse(new string(address.SkipWhile(char.IsLetter).ToArray()));

            switch (area)
            {
                case "D":  return count == 1 ? (object)ReadD(index, 1)[0] : ReadD(index, count);
                case "DI": return count == 1 ? (object)ReadDInt(index) : ReadDIntArray(index, count);
                case "R":  return count == 1 ? (object)ReadFloat(index) : ReadFloatArray(index, count);
                case "M":  return ReadM(index, count);
                case "X":  return ReadX(index, count);
                case "Y":  return ReadY(index, count);
                case "S":  return ReadS(index, count);
                case "C":  return ReadC(index, count);
                case "T":  return ReadT(index, count);
                default:   throw new NotSupportedException($"Unsupported area: {area}");
            }
        }

        public void Write(string address, object value)
        {
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("Address không được null hoặc rỗng", nameof(address));

            string area  = new string(address.TakeWhile(char.IsLetter).ToArray()).ToUpper();
            int    index = int.Parse(new string(address.SkipWhile(char.IsLetter).ToArray()));

            switch (area)
            {
                case "D":
                    if (value is short s)        WriteD(index, new short[] { s });
                    else if (value is short[] sa) WriteD(index, sa);
                    else throw new ArgumentException("Value phải là short hoặc short[] cho D register");
                    break;
                case "DI":
                    if (value is int i)          WriteDInt(index, i);
                    else if (value is int[] ia)   WriteDIntArray(index, ia);
                    else throw new ArgumentException("Value phải là int hoặc int[] cho DINT");
                    break;
                case "R":
                    if (value is float f)         WriteFloat(index, f);
                    else if (value is float[] fa)  WriteFloatArray(index, fa);
                    else throw new ArgumentException("Value phải là float hoặc float[] cho REAL");
                    break;
                case "M":
                    if (value is bool b)           WriteM(index, new bool[] { b });
                    else if (value is bool[] ba)   WriteM(index, ba);
                    else throw new ArgumentException("Value phải là bool hoặc bool[] cho M coil");
                    break;
                case "Y":
                    if (value is bool b2)          WriteY(index, new bool[] { b2 });
                    else if (value is bool[] ba2)  WriteY(index, ba2);
                    else throw new ArgumentException("Value phải là bool hoặc bool[] cho Y output");
                    break;
                case "S":
                    if (value is bool b3)          WriteS(index, new bool[] { b3 });
                    else if (value is bool[] ba3)  WriteS(index, ba3);
                    else throw new ArgumentException("Value phải là bool hoặc bool[] cho S relay");
                    break;
                case "C":
                    if (value is short sc)         WriteC(index, new short[] { sc });
                    else if (value is short[] sac) WriteC(index, sac);
                    else throw new ArgumentException("Value phải là short hoặc short[] cho Counter");
                    break;
                case "T":
                    if (value is short st)         WriteT(index, new short[] { st });
                    else if (value is short[] sat) WriteT(index, sat);
                    else throw new ArgumentException("Value phải là short hoặc short[] cho Timer");
                    break;
                default:
                    throw new NotSupportedException($"Unsupported area: {area}");
            }
        }

        // ====== IDisposable ======

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            if (disposing)
            {
                lock (_reconnectLock)
                {
                    _ctsReconnect?.Cancel();
                    _ctsReconnect?.Dispose();
                }
                if (_master is IDisposable disposableMaster)
                    disposableMaster.Dispose();
                _masterLock.Dispose();
            }
            _disposed = true;
        }
    }
}
