using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace IconBreaker;

/// <summary>GitHub 上「最新版本」的必要信息。</summary>
internal sealed class ReleaseInfo
{
    public required string Tag { get; init; }
    public required Version Version { get; init; }
    public required string AssetUrl { get; init; }
}

/// <summary>
/// 检查更新：读取 GitHub 仓库的 latest release，比较版本号，下载 zip 并交给一个临时脚本替换文件后重启。
/// 仓库地址有两种配法（后者优先）：本文件顶部的常量，或 exe 同目录的 update.json。
/// </summary>
internal static class UpdateService
{
    // ====== 发布前只需要改这里：换成你自己的 GitHub 仓库 ======
    // 例如 https://github.com/yourname/desktop-icon-breaker 就填 "yourname" 和 "desktop-icon-breaker"
    private const string DefaultOwner = "majohiro";
    private const string DefaultRepo = "desktop-icon-breaker";
    private const string DefaultAsset = "IconBreaker-win-x64.zip";
    private const string DefaultApiBase = "https://api.github.com";
    // =========================================================

    private static string _owner = DefaultOwner;
    private static string _repo = DefaultRepo;
    private static string _asset = DefaultAsset;
    private static string _apiBase = DefaultApiBase;

    // 第一次用到这个类时就把 update.json 读进来，保证 IsConfigured 的判断是准的
    static UpdateService() => LoadConfig();

    public static string CurrentVersionText
    {
        get
        {
            var v = CurrentVersion;
            return $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";
        }
    }

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_owner) && !string.IsNullOrWhiteSpace(_repo);

    /// <summary>读 exe 同目录的 update.json（可选），允许 fork 不重新编译就改更新源。</summary>
    public static void LoadConfig()
    {
        _owner = DefaultOwner; _repo = DefaultRepo; _asset = DefaultAsset; _apiBase = DefaultApiBase;
        try
        {
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "update.json");
            if (!File.Exists(path)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.TryGetProperty("owner", out var o) && o.ValueKind == JsonValueKind.String) _owner = o.GetString() ?? _owner;
            if (root.TryGetProperty("repo", out var r) && r.ValueKind == JsonValueKind.String) _repo = r.GetString() ?? _repo;
            if (root.TryGetProperty("asset", out var a) && a.ValueKind == JsonValueKind.String) _asset = a.GetString() ?? _asset;
            if (root.TryGetProperty("apiBase", out var b) && b.ValueKind == JsonValueKind.String) _apiBase = b.GetString() ?? _apiBase;
        }
        catch { /* 配置文件坏了就走默认值 */ }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        // GitHub API 要求带 User-Agent
        client.DefaultRequestHeaders.UserAgent.ParseAdd("IconBreaker-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>查最新版本；没有更高版本时返回 null。</summary>
    public static async Task<ReleaseInfo?> CheckAsync()
    {
        LoadConfig();
        if (!IsConfigured) return null;
        var url = $"{_apiBase.TrimEnd('/')}/repos/{_owner}/{_repo}/releases/latest";
        using var client = CreateClient();
        using var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var doc = await JsonDocument.ParseAsync(stream);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? "" : "";
        var version = ParseVersion(tag);
        if (version is null) throw new InvalidOperationException($"无法识别版本号：{tag}");
        if (version <= new Version(CurrentVersion.Major, CurrentVersion.Minor, Math.Max(CurrentVersion.Build, 0))) return null;

        var assetUrl = "";
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!string.Equals(name, _asset, StringComparison.OrdinalIgnoreCase)) continue;
                assetUrl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                break;
            }
        }
        if (assetUrl.Length == 0) throw new InvalidOperationException($"该版本里没找到 {_asset} 附件");

        return new ReleaseInfo { Tag = tag, Version = version, AssetUrl = assetUrl };
    }

    private static Version? ParseVersion(string tag)
    {
        var text = (tag ?? "").Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text[1..];
        var dash = text.IndexOf('-');
        if (dash > 0) text = text[..dash];
        return Version.TryParse(text, out var v) ? v : null;
    }

    /// <summary>下载更新包并解压到临时目录，返回该目录。</summary>
    public static async Task<string> DownloadAndStageAsync(ReleaseInfo info, IProgress<double>? progress = null)
    {
        var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"IconBreaker-update-{stamp}");
        Directory.CreateDirectory(root);
        var zipPath = System.IO.Path.Combine(root, "update.zip");
        var staged = System.IO.Path.Combine(root, "staged");
        Directory.CreateDirectory(staged);

        using (var client = CreateClient())
        using (var response = await client.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1;
            await using var input = await response.Content.ReadAsStreamAsync();
            await using var output = File.Create(zipPath);
            var buffer = new byte[81920];
            long read = 0;
            int n;
            while ((n = await input.ReadAsync(buffer)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, n));
                read += n;
                if (total > 0) progress?.Report(read * 100.0 / total);
            }
        }

        progress?.Report(100);
        ZipFile.ExtractToDirectory(zipPath, staged, true);
        try { File.Delete(zipPath); } catch { }
        return staged;
    }

    /// <summary>写一个临时 PowerShell 脚本：等本进程退出后覆盖文件并重新启动。</summary>
    public static void LaunchUpdater(string stagedDir)
    {
        var appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        // 用 dotnet run 启动时 ProcessPath 是 dotnet.exe，重启时应当拉起真正的游戏 exe
        var exeName = "IconBreaker.exe";
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath) && !processPath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            exeName = System.IO.Path.GetFileName(processPath) ?? exeName;
        var scriptPath = System.IO.Path.Combine(stagedDir, "..", "apply-update.ps1");
        scriptPath = System.IO.Path.GetFullPath(scriptPath);

        var script = $@"
$ErrorActionPreference = 'SilentlyContinue'
$log = Join-Path $env:TEMP 'iconbreaker-update.log'
'--- ' + (Get-Date).ToString('s') + ' update start' | Out-File -FilePath $log -Encoding utf8
for ($i = 0; $i -lt 240; $i++) {{
    if (-not (Get-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 250
}}
Start-Sleep -Milliseconds 600
& ""$env:SystemRoot\System32\robocopy.exe"" '{stagedDir}' '{appDir}' /E /IS /IT /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
""robocopy exit=$LASTEXITCODE"" | Out-File -FilePath $log -Append -Encoding utf8
Start-Process -FilePath (Join-Path '{appDir}' '{exeName}') -WorkingDirectory '{appDir}'
Start-Sleep -Seconds 2
Remove-Item -LiteralPath '{stagedDir}' -Recurse -Force
Remove-Item -LiteralPath '{scriptPath}' -Force
";
        // PowerShell 5.1 需要 BOM 才能正确解析中文路径，这里明确写 UTF-8 BOM
        File.WriteAllText(scriptPath, script, new UTF8Encoding(true));

        // 必须用全路径：部分环境下 PATH 里没有 powershell.exe，裸名字会直接启动失败
        var psPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(psPath)) psPath = "powershell.exe";

        var psi = new ProcessStartInfo
        {
            FileName = psPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = appDir
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-WindowStyle");
        psi.ArgumentList.Add("Hidden");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        Process.Start(psi);
    }
}
