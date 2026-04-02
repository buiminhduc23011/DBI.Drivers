using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DBI.Drivers.Delta.PLC.DataTypes
{
    /// <summary>
    /// Các loại vùng nhớ trong PLC Delta
    /// </summary>
    public enum DeltaRegisterType
    {
        D,   // Data register (word)
        M,   // Internal relay (bit)
        X,   // Input (bit)
        Y,   // Output (bit)
        S,   // Special relay (bit)
        T,   // Timer (word + coil)
        C    // Counter (word + coil)
    }
}
