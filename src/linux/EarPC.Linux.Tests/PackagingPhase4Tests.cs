using Xunit;

namespace EarPC.Linux.Tests;

public sealed class PackagingPhase4Tests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "linux", "EarPC.Linux.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Unable to locate repository root from test directory.");
    }

    [Theory]
    [InlineData("packaging/linux/desktop/nothing-ear-pc.desktop")]
    [InlineData("packaging/linux/desktop/io.github.mr1124.nothing_ear_pc.metainfo.xml")]
    [InlineData("packaging/linux/deb/control.in")]
    [InlineData("packaging/linux/deb/prerm")]
    [InlineData("packaging/linux/deb/postinst")]
    [InlineData("packaging/linux/deb/postrm")]
    [InlineData("packaging/linux/rpm/nothing-ear-pc.spec")]
    [InlineData("packaging/linux/appimage/AppRun")]
    [InlineData("packaging/linux/arch/PKGBUILD")]
    [InlineData("packaging/linux/flatpak/io.github.mr1124.nothing_ear_pc.yml")]
    [InlineData("scripts/build-linux-release.sh")]
    [InlineData("scripts/build-linux-release.ps1")]
    [InlineData(".github/workflows/linux-release.yml")]
    [InlineData(".github/workflows/windows-release.yml")]
    public void LinuxPackagingAndReleaseFilesExistWithoutWindowsLineEndingsWhereRequired(string relativePath)
    {
        var repoRoot = FindRepoRoot();
        var fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(fullPath), $"Missing packaging/release file: {relativePath}");

        if (!relativePath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            var raw = File.ReadAllText(fullPath);
            Assert.DoesNotContain("\r\n", raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LinuxDesktopEntryAndControlTemplatesContainRequiredMetadata()
    {
        var repoRoot = FindRepoRoot();

        var desktop = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "desktop", "nothing-ear-pc.desktop"));
        Assert.Contains("Exec=/usr/bin/nothing-ear-pc %U", desktop, StringComparison.Ordinal);
        Assert.Contains("Icon=nothing-ear-pc", desktop, StringComparison.Ordinal);
        Assert.Contains("StartupWMClass=NothingEarPC", desktop, StringComparison.Ordinal);

        var control = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "deb", "control.in"));
        Assert.Contains("Package: nothing-ear-pc", control, StringComparison.Ordinal);
        Assert.Contains("libwebkit2gtk-4.1-0 | libwebkit2gtk-4.0-37", control, StringComparison.Ordinal);
        Assert.Contains("bluez", control, StringComparison.Ordinal);
        Assert.DoesNotContain("libicu74", control, StringComparison.Ordinal);

        var prerm = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "deb", "prerm"));
        Assert.Contains("pkill -x NothingEarPC", prerm, StringComparison.Ordinal);

        var postinst = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "deb", "postinst"));
        Assert.Contains("pkill -x NothingEarPC", postinst, StringComparison.Ordinal);

        var postrm = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "deb", "postrm"));
        Assert.Contains("update-desktop-database", postrm, StringComparison.Ordinal);

        var spec = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "rpm", "nothing-ear-pc.spec"));
        Assert.Contains("Requires:       webkit2gtk4.1", spec, StringComparison.Ordinal);
        Assert.Contains("AGPL-3.0-only", spec, StringComparison.Ordinal);
        Assert.Contains("%license LICENSE", spec, StringComparison.Ordinal);

        var pkgbuild = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "arch", "PKGBUILD"));
        Assert.Contains("webkit2gtk-4.1", pkgbuild, StringComparison.Ordinal);
        Assert.Contains("AGPL-3.0-only", pkgbuild, StringComparison.Ordinal);
        Assert.Contains("512x512", pkgbuild, StringComparison.Ordinal);

        Assert.True(File.Exists(Path.Combine(repoRoot, "LICENSE")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "Directory.Build.props")));
    }
}
