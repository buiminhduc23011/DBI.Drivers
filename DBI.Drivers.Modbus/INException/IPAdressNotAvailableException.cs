using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DBI.Drivers.Modbus.INException
{
    public class IPAdressNotAvailableException : Exception
    {
        public IPAdressNotAvailableException()
            : base("Mã lỗi 03: Địa chỉ IP không có trong mạng") { }

        public IPAdressNotAvailableException(string message)
            : base(string.Format("Mã lỗi 03: {0}", message)) { }

        public IPAdressNotAvailableException(string format, params object[] args)
            : base(string.Format(format, args)) { }

        public IPAdressNotAvailableException(string message, Exception innerException)
            : base(message, innerException) { }

        public IPAdressNotAvailableException(string format, Exception innerException, params object[] args)
            : base(string.Format(format, args), innerException) { }
    }
}
