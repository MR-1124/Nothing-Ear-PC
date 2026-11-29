using System.IO;
using EarPC.Bluetooth;
using Xunit;

namespace EarPC.Tests;

public sealed class AppEnvironmentTests
{
    [Fact]
    public void Resolve_DefaultsToInstalledMode_WhenNoFlagOrMarkerExists()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"earpc-test-{Guid.NewGuid():N}");
        string tempLocal = Path.Combine(Path.GetTempPath(), $"earpc-local-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);

        try
        {
            AppEnvironment env = AppEnvironment.Resolve([], tempBase, tempLocal);

            Assert.False(env.IsPortable);
            Assert.Equal(Path.Combine(tempLocal, AppEnvironment.AppFolderName), env.DataDirectory);
            Assert.Equal(Path.Combine(tempLocal, AppEnvironment.AppFolderName, "WebView2"), env.WebView2UserDataDirectory);
        }
        finally
        {
            Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public void Resolve_UsesPortableDataDirectory_WhenMarkerFileExists()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"earpc-test-{Guid.NewGuid():N}");
        string tempLocal = Path.Combine(Path.GetTempPath(), $"earpc-local-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);
        File.WriteAllText(Path.Combine(tempBase, AppEnvironment.PortableMarkerFileName), "");

        try
        {
            AppEnvironment env = AppEnvironment.Resolve([], tempBase, tempLocal);

            Assert.True(env.IsPortable);
            Assert.Equal(Path.Combine(tempBase, "data"), env.DataDirectory);
            Assert.Equal(Path.Combine(tempBase, "data", "WebView2"), env.WebView2UserDataDirectory);
        }
        finally
        {
            Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public void Resolve_UsesPortableDataDirectory_WhenCliFlagProvided()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"earpc-test-{Guid.NewGuid():N}");
        string tempLocal = Path.Combine(Path.GetTempPath(), $"earpc-local-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);

        try
        {
            AppEnvironment env = AppEnvironment.Resolve(["--portable"], tempBase, tempLocal);

            Assert.True(env.IsPortable);
            Assert.Equal(Path.Combine(tempBase, "data"), env.DataDirectory);
        }
        finally
        {
            Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public void Resolve_UsesPortableDataDirectory_WhenDefaultPortableIsTrue()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"earpc-test-{Guid.NewGuid():N}");
        string tempLocal = Path.Combine(Path.GetTempPath(), $"earpc-local-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);

        try
        {
            AppEnvironment env = AppEnvironment.Resolve([], tempBase, tempLocal, defaultPortable: true);

            Assert.True(env.IsPortable);
            Assert.Equal(Path.Combine(tempBase, "data"), env.DataDirectory);
        }
        finally
        {
            Directory.Delete(tempBase, recursive: true);
        }
    }
}
