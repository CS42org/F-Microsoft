using System.Reflection;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("SysPilot")]
[assembly: AssemblyProduct("SysPilot")]
[assembly: AssemblyCompany("CS42.org")]
[assembly: AssemblyCopyright("Developed by CS42.org (https://cs42.org)")]
[assembly: AssemblyDescription("Windows control center")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

// Without this line Windows runs the app in .NET 4.0 compatibility mode, where file paths
// longer than 260 characters can't be cleaned and the window isn't rescaled between screens.
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
