// net48 does not ship IsExternalInit; C# 9 `init` accessors need it.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
