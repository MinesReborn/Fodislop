// net48 не знает init-аксессоров, на которых держатся записи (record struct);
// компилятору достаточно знать, что такой тип существует.
namespace System.Runtime.CompilerServices;

internal static class IsExternalInit
{
}
