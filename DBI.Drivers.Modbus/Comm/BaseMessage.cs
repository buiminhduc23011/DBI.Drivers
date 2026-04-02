using System;
using System.Collections.Generic;
using DBI.Drivers.Modbus.INException;

namespace DBI.Drivers.Modbus.Comm
{
    /// <summary>
    /// Abstract base class chứa Modbus function code constants và exception handler.
    /// </summary>
    public abstract class BaseMessage
    {
        protected const string CONNECTED    = "CONNECTED";
        protected const string DISCONNECTED = "DISCONNECTED";

        #region Function codes

        protected const byte FUNCTION_01 = 1;
        protected const byte FUNCTION_02 = 2;
        protected const byte FUNCTION_03 = 3;
        protected const byte FUNCTION_04 = 4;
        protected const byte FUNCTION_05 = 5;
        protected const byte FUNCTION_06 = 6;
        protected const byte FUNCTION_15 = 15;
        protected const byte FUNCTION_16 = 16;
        protected const byte FUNCTION_17 = 17;

        public static Dictionary<int, string> GetCommands()
        {
            return new Dictionary<int, string>
            {
                { 1,  "Read Coil Status" },
                { 2,  "Read Input Status" },
                { 3,  "Read Holding Register" },
                { 4,  "Read Input Register" },
                { 5,  "Write Single Coil" },
                { 6,  "Write Single Register" },
                { 15, "Write Multiple Coils" },
                { 16, "Write Multiple Registers" },
            };
        }

        #endregion

        /// <summary>
        /// Parse và throw exception Modbus tương ứng từ response bytes.
        /// Yêu cầu messageReceived có ít nhất 3 bytes.
        /// </summary>
        public void ModbusExcetion(byte[] messageReceived)
        {
            if (messageReceived == null || messageReceived.Length < 3)
                return;

            switch (messageReceived[1])
            {
                case 129: // 0x81
                case 130: // 0x82
                case 131: // 0x83
                case 132: // 0x84
                case 133: // 0x85
                case 134: // 0x86
                case 143: // 0x8F
                case 144: // 0x90
                    switch (messageReceived[2])
                    {
                        case 1:  throw new IllegalFunctionException();
                        case 2:  throw new IllegalDataAddressException();
                        case 3:  throw new IllegalDataValueException();
                        case 4:  throw new SlaveDeviceFailureException();
                        case 5:  throw new AcknowledgeException();
                        case 6:  throw new SlaveDeviceBusyException();
                        case 7:  throw new NegativeKnowledgementException();
                        case 8:  throw new MemoryParityErrorException();
                        case 10: throw new GatewayPathUnavailableException();
                        case 11: throw new GatewayTargetDeviceFailedToRespondException();
                        default: break;
                    }
                    break;
            }
        }
    }
}
