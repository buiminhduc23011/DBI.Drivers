using System;

namespace DBI.Drivers.Delta.PLC.DataTypes
{
    /// <summary>
    /// Đại diện cho một biến trong PLC
    /// </summary>
    public class PlcTag
    {
        public string Name { get; set; }            // Tên biến (VD: MotorSpeed)
        public DeltaRegisterType RegisterType { get; set; } // Vùng nhớ (D, M, X, Y…)
        public int Address { get; set; }            // Địa chỉ bắt đầu (VD: 100 => D100)
        public Type DataType { get; set; }          // Kiểu dữ liệu (short, int, float…)
        public object? Value { get; set; }          // Giá trị hiện tại

        public PlcTag(string name, DeltaRegisterType type, int address, Type dataType)
        {
            Name = name;
            RegisterType = type;
            Address = address;
            DataType = dataType;
        }

        public override string ToString()
        {
            return $"{Name} [{RegisterType}{Address}] ({DataType.Name}) = {Value}";
        }
    }
}
