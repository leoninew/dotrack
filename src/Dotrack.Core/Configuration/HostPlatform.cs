namespace Dotrack.Core.Configuration;

/// <summary>
/// Operating system family used for platform-standard host directory resolution.
/// </summary>
public enum HostPlatform
{
    /// <summary>Microsoft Windows.</summary>
    Windows = 0,

    /// <summary>Apple macOS.</summary>
    MacOS = 1,

    /// <summary>Linux and other XDG-compliant Unix systems.</summary>
    Linux = 2,
}

/// <summary>
/// Detects the current <see cref="HostPlatform"/> at runtime.
/// </summary>
public static class HostPlatformDetector
{
    /// <summary>
    /// Gets the current operating system platform.
    /// </summary>
    public static HostPlatform Current
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                return HostPlatform.Windows;
            }

            if (OperatingSystem.IsMacOS())
            {
                return HostPlatform.MacOS;
            }

            return HostPlatform.Linux;
        }
    }
}
