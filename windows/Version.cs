using System.Reflection;

[assembly: AssemblyProduct("Parachuting")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]
[assembly: AssemblyInformationalVersion("0.1.0-preview.13")]
#if INSTALLER
[assembly: AssemblyTitle("Parachuting Setup")]
#elif UNINSTALLER
[assembly: AssemblyTitle("Uninstall Parachuting")]
#else
[assembly: AssemblyTitle("Parachuting for Windows")]
#endif
