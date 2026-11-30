using System.Runtime.InteropServices;

// SEC-013: every native library this assembly imports is a Windows system DLL; load it only from System32, never from
// the application folder, the current directory or PATH.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
