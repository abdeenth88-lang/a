AB Bridges for Revit 2024 (.NET Framework 4.8) - same features as the Revit 2025 version (GitHub 831708b).

BUILD
1. Close Revit 2024.
2. Needs the .NET SDK (dotnet) and internet the first time (NuGet: Nice3point.Revit.Api 2024).
3. Double-click Build.bat. It writes build_log.txt and shows the errors / "installed".
4. Open Revit 2024: tab "AB Bridges".

REMOVE (uninstall) from Revit 2024
1. Close Revit.
2. Open %APPDATA%\Autodesk\Revit\Addins\2024
3. Delete the file ABBridges.addin and the folder ABBridges.
4. Open Revit: the tab is gone.
