using System.Reflection;

// Partagé par EcransTray.exe et EcransTray-Setup.exe (compilé avec /define:SETUP)
#if SETUP
[assembly: AssemblyTitle("Installation d'EcransTray")]
#else
[assembly: AssemblyTitle("EcransTray")]
#endif
[assembly: AssemblyProduct("EcransTray")]
[assembly: AssemblyCompany("ferreroantoine")]
[assembly: AssemblyCopyright("Copyright (c) 2026 ferreroantoine - licence MIT")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]
[assembly: AssemblyInformationalVersion("0.3.0")]
