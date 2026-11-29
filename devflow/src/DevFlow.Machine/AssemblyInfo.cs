using System.Runtime.Versioning;

// The program runs on macOS and Linux alone, as its RuntimeIdentifiers say, so the Unix file modes
// that keep its key private are always there.
[assembly: SupportedOSPlatform("macos")]
[assembly: SupportedOSPlatform("linux")]