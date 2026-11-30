using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;

[assembly: InternalsVisibleTo("MetaQuestTrayTool.Tests")]

// SEC-013: every native library this assembly imports is a Windows system DLL; load it only from System32, never from
// the application folder, the current directory or PATH (a source test keeps the imports to system DLLs).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                //(used if a resource is not found in the page,
                                                // or application resource dictionaries)
    ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                //(used if a resource is not found in the page,
                                                // app, or any theme specific resource dictionaries)
)]
