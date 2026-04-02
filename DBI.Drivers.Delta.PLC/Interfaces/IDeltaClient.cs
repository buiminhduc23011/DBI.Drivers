using System;

namespace DBI.Drivers.Delta.PLC.Interfaces
{
    public interface IDeltaClient : IDisposable
    {
        // ====== Connection ======
        void Connect();
        void Disconnect();
        bool IsConnected { get; }
        // Tùy chọn AutoReconnect
        bool AutoReconnect { get; set; }   // Bật/tắt chế độ tự động kết nối lại
        int ReconnectInterval { get; set; } // Thời gian chờ giữa các lần retry (ms)
        int MaxRetry { get; set; }          // Số lần thử tối đa (-1 = vô hạn)

        // ====== WORD (D Register) ======
        short[] ReadD(int start, int count);
        void WriteD(int start, short[] values);

        // ====== Double Word (Int32) ======
        int ReadDInt(int start);
        int[] ReadDIntArray(int start, int count);
        void WriteDInt(int start, int value);
        void WriteDIntArray(int start, int[] values);

        // ====== Float (REAL, 2 Word) ======
        float ReadFloat(int start);
        float[] ReadFloatArray(int start, int count);
        void WriteFloat(int start, float value);
        void WriteFloatArray(int start, float[] values);

        // ====== Coil (M, X, Y, S) ======
        bool[] ReadM(int start, int count);
        void WriteM(int start, bool[] values);

        bool[] ReadX(int start, int count);   // Input
        bool[] ReadY(int start, int count);   // Output
        void WriteY(int start, bool[] values); // Điều khiển output
        bool[] ReadS(int start, int count);   // State relays
        void WriteS(int start, bool[] values);

        // ====== Counter (C) ======
        short[] ReadC(int start, int count);   // Current value (word)
        void WriteC(int start, short[] values);
        bool[] ReadCStatus(int start, int count); // Coil của Counter (C-bit)

        // ====== Timer (T) ======
        short[] ReadT(int start, int count);   // Current value (word)
        void WriteT(int start, short[] values);
        bool[] ReadTStatus(int start, int count); // Coil của Timer (T-bit)

        // ====== BCD (nếu cần cho Timer/Counter BCD mode) ======
        int ReadBCD(int dRegister);
        void WriteBCD(int dRegister, int value);

        // ====== Generic API (optional) ======
        object Read(string address, int count = 1);
        void Write(string address, object value);
    }
}
