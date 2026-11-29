using System.IO;
using System.Reflection;
using System.Text;
using EarPC.Bluetooth;

namespace EarPC.App.Services;

public sealed record VirtualAssetResponse(
    int StatusCode,
    string ReasonPhrase,
    string ContentType,
    byte[] Body);

/// <summary>
/// Serves embedded ear-web assets and desktop UI overrides under https://ear.local/.
/// </summary>
public sealed class VirtualAssetRouter
{
    private const string EarWebPrefix = "ear-web/";
    private const string DesktopUiPrefix = "desktop-ui/";

    private static readonly byte[] ServiceWorkerNoOpBytes = Encoding.UTF8.GetBytes(
        """
        self.addEventListener("install", () => self.skipWaiting());
        self.addEventListener("activate", (event) => event.waitUntil(self.clients.claim()));
        """);

    private static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".htm"] = "text/html; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".webp"] = "image/webp",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".ico"] = "image/x-icon",
        [".otf"] = "font/otf",
        [".ttf"] = "font/ttf",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2"
    };

    private readonly Assembly _assembly;
    private readonly Dictionary<string, string> _resourceMap;

    public VirtualAssetRouter(Assembly? resourceAssembly = null)
    {
        _assembly = resourceAssembly ?? typeof(VirtualAssetRouter).Assembly;
        _resourceMap = BuildResourceIndex(_assembly);
    }

    public IReadOnlyCollection<string> IndexedPaths => _resourceMap.Keys;

    public bool TryResolve(string requestUri, out VirtualAssetResponse response)
    {
        response = default!;
        if (!Uri.TryCreate(requestUri, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, BluetoothProtocolConstants.VirtualHost, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? normalizedPath = NormalizeRelativePath(uri.AbsolutePath);
        if (normalizedPath is null)
        {
            response = new VirtualAssetResponse(400, "Bad Request", "text/plain; charset=utf-8", "Invalid path"u8.ToArray());
            return true;
        }

        if (string.Equals(normalizedPath, "sw.js", StringComparison.OrdinalIgnoreCase))
        {
            response = new VirtualAssetResponse(200, "OK", "application/javascript; charset=utf-8", ServiceWorkerNoOpBytes);
            return true;
        }

        string mappedPath = MapRouteToAssetPath(normalizedPath);
        if (!_resourceMap.TryGetValue(mappedPath, out string? manifestName))
        {
            response = new VirtualAssetResponse(404, "Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes($"Not found: /{mappedPath}"));
            return true;
        }

        using Stream? stream = _assembly.GetManifestResourceStream(manifestName);
        if (stream is null)
        {
            response = new VirtualAssetResponse(500, "Internal Server Error", "text/plain; charset=utf-8", "Missing embedded resource stream"u8.ToArray());
            return true;
        }

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        byte[] bytes = ms.ToArray();

        if (ShouldEnhanceDevicePageHtml(mappedPath))
        {
            bytes = InjectDesktopLayerIntoMainControlHtml(bytes);
        }

        string contentType = GetContentType(mappedPath);
        response = new VirtualAssetResponse(200, "OK", contentType, bytes);
        return true;
    }

    public static string MapRouteToAssetPath(string normalizedPath)
    {
        if (string.IsNullOrEmpty(normalizedPath) || string.Equals(normalizedPath, "index.html", StringComparison.OrdinalIgnoreCase))
        {
            return "index.html";
        }

        // ear-web navigates with extensionless routes like "MainControl_one"
        if (!normalizedPath.Contains('/', StringComparison.Ordinal) &&
            normalizedPath.StartsWith("MainControl_", StringComparison.OrdinalIgnoreCase))
        {
            string fileName = normalizedPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                ? normalizedPath
                : $"{normalizedPath}.html";
            return $"MainControl/{fileName}";
        }

        if (normalizedPath.StartsWith("MainControl/MainControl_", StringComparison.OrdinalIgnoreCase) &&
            !normalizedPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            return $"{normalizedPath}.html";
        }

        return normalizedPath;
    }

    public static string? NormalizeRelativePath(string absolutePath)
    {
        string decoded = Uri.UnescapeDataString(absolutePath).Replace('\\', '/').TrimStart('/');
        var segments = decoded.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string seg in segments)
        {
            if (seg == "." || seg == "..")
            {
                return null;
            }
        }
        return string.Join('/', segments);
    }

    public static string GetContentType(string path)
    {
        string ext = Path.GetExtension(path);
        return MimeTypes.TryGetValue(ext, out string? mime)
            ? mime
            : "application/octet-stream";
    }

    private static bool ShouldEnhanceDevicePageHtml(string mappedPath)
    {
        return mappedPath.StartsWith("MainControl/", StringComparison.OrdinalIgnoreCase) &&
               mappedPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] InjectDesktopLayerIntoMainControlHtml(byte[] htmlBytes)
    {
        string html = Encoding.UTF8.GetString(htmlBytes);
        const string injection =
            "\n    <link href=\"/desktop-theme.css\" rel=\"stylesheet\" />\n    <script src=\"/desktop-shell.js\"></script>\n";

        html = html.Replace("<title>ear (web)</title>", "<title>Nothing Ear (PC)</title>", StringComparison.OrdinalIgnoreCase);

        int headCloseIndex = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (headCloseIndex >= 0)
        {
            html = html.Insert(headCloseIndex, injection);
        }

        return Encoding.UTF8.GetBytes(html);
    }

    private static Dictionary<string, string> BuildResourceIndex(Assembly assembly)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string[] names = assembly.GetManifestResourceNames();

        // First pass: index upstream ear-web/res assets
        foreach (string rawName in names)
        {
            string normalized = rawName.Replace('\\', '/');
            if (normalized.StartsWith(EarWebPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string key = normalized[EarWebPrefix.Length..];
                map[key] = rawName;
            }
        }

        // Second pass: desktop-ui overrides layer over ear-web assets
        foreach (string rawName in names)
        {
            string normalized = rawName.Replace('\\', '/');
            if (normalized.StartsWith(DesktopUiPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string key = normalized[DesktopUiPrefix.Length..];
                map[key] = rawName;
            }
        }

        return map;
    }
}
