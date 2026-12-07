// AB Bridges for Revit 2024 (.NET Framework 4.8): small pieces that .NET 8 has and .NET Framework has not.

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ABBridgesRevit
{
    // keys compared by reference (System.Collections.Generic.ReferenceEqualityComparer is .NET 5+)
    internal sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();
        public new bool Equals(object x, object y) => ReferenceEquals(x, y);
        public int GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
    }
}
