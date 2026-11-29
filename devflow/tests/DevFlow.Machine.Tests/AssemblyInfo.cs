using System.Runtime.Versioning;

// Drops the run's migrated template of Dev flow's database once every test has run, as
// DevFlow.Tests does for its own.
[assembly: AssemblyFixture(typeof(DevFlow.Tests.Templates))]

// The program runs on macOS and Linux alone, and so do its tests, which read its files' modes.
[assembly: SupportedOSPlatform("macos")]
[assembly: SupportedOSPlatform("linux")]