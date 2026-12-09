using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;

namespace ShuangpinIme.Core.Ai;

public sealed record AiAssetsStatus(
    bool HasRuntime,
    bool HasModel,
    string RuntimePath,
    string ModelPath,
    long ModelSizeBytes,
    IReadOnlyList<string> AvailableModels);

/// <summary>
/// Manages local llama.cpp runtime (llama.dll + ggml*.dll) and 4-bit quantized GGUF models
/// with multi-mirror accelerated downloads and GGUF header validation.
/// </summary>
public static class AiModelManager
{
    public const string LlamaReleaseTag = "b13098";
    public const string LlamaZipAssetName = "llama-b13098-bin-win-cpu-x64.zip";
    public const string DefaultModelFileName = "qwen2.5-0.5b-instruct-q4_k_m.gguf";
    public const string DefaultModelDisplayName = "Qwen2.5-0.5B-Instruct (Q4_K_M, ~398 MB)";

    private static readonly string[] RuntimeUrls =
    [
        $"https://ghfast.top/https://github.com/ggml-org/llama.cpp/releases/download/{LlamaReleaseTag}/{LlamaZipAssetName}",
        $"https://gh-proxy.com/https://github.com/ggml-org/llama.cpp/releases/download/{LlamaReleaseTag}/{LlamaZipAssetName}",
        $"https://github.com/ggml-org/llama.cpp/releases/download/{LlamaReleaseTag}/{LlamaZipAssetName}"
    ];

    private static readonly string[] DefaultModelUrls =
    [
        $"https://hf-mirror.com/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/{DefaultModelFileName}",
        $"https://modelscope.cn/models/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/master/{DefaultModelFileName}",
        $"https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/{DefaultModelFileName}"
    ];

    public static AiAssetsStatus GetStatus(string aiDir, string? preferredModelFileName = null)
    {
        string runtimePath = Path.Combine(aiDir, "llama.dll");
        bool hasRuntime = IsRuntimeComplete(aiDir);

        string targetName = string.IsNullOrWhiteSpace(preferredModelFileName)
            ? DefaultModelFileName
            : preferredModelFileName;

        var models = new List<string>();
        if (Directory.Exists(aiDir))
        {
            foreach (string f in Directory.GetFiles(aiDir, "*.gguf"))
                models.Add(Path.GetFileName(f));
        }

        string modelPath = Path.Combine(aiDir, targetName);
        if (!File.Exists(modelPath) && models.Count > 0)
            modelPath = Path.Combine(aiDir, models[0]);

        bool hasModel = File.Exists(modelPath) && ValidateGgufMagic(modelPath);
        long size = hasModel ? new FileInfo(modelPath).Length : 0;

        return new AiAssetsStatus(hasRuntime, hasModel, runtimePath, modelPath, size, models);
    }

    public static bool ValidateGgufMagic(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            if (fs.Length < 1024) return false;
            Span<byte> magic = stackalloc byte[4];
            if (fs.Read(magic) != 4) return false;
            return magic[0] == (byte)'G' && magic[1] == (byte)'G' && magic[2] == (byte)'U' && magic[3] == (byte)'F';
        }
        catch
        {
            return false;
        }
    }

    public static (bool Success, string? DestFileName, string? Error) ImportLocalModel(string sourcePath, string aiDir)
    {
        if (!File.Exists(sourcePath))
            return (false, null, "所选文件不存在。");
        if (!ValidateGgufMagic(sourcePath))
            return (false, null, "该文件不是有效的 GGUF 模型文件（文件头校验失败）。");

        Directory.CreateDirectory(aiDir);
        string fileName = Path.GetFileName(sourcePath);
        string destPath = Path.Combine(aiDir, fileName);

        if (!Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
            File.Copy(sourcePath, destPath, overwrite: true);

        return (true, fileName, null);
    }

    public static async Task<(bool Success, string? Error)> DownloadRuntimeAndModelAsync(
        string aiDir,
        string? modelFileName,
        Action<int, string>? onProgress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(aiDir);
        string targetModel = string.IsNullOrWhiteSpace(modelFileName) ? DefaultModelFileName : modelFileName;

        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XiaoShuangIme-PLUS/2.0");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));

        if (!IsRuntimeComplete(aiDir))
        {
            onProgress?.Invoke(1, "正在下载 llama.cpp 推理引擎...");
            var rtRes = await DownloadRuntimeAsync(http, aiDir, pct =>
                onProgress?.Invoke(Math.Clamp(pct / 5, 1, 20), $"正在下载推理引擎 ({pct}%)..."), ct);
            if (!rtRes.Success)
                return rtRes;
        }

        string modelPath = Path.Combine(aiDir, targetModel);
        if (!File.Exists(modelPath) || !ValidateGgufMagic(modelPath))
        {
            onProgress?.Invoke(20, "正在下载 Qwen2.5-0.5B 中文小模型...");
            var modelRes = await DownloadModelAsync(http, aiDir, targetModel, pct =>
                onProgress?.Invoke(20 + (int)(pct * 0.8), $"正在下载中文小模型 ({pct}%)..."), ct);
            if (!modelRes.Success)
                return modelRes;
        }

        onProgress?.Invoke(100, "下载完成，AI 预测引擎已就绪！");
        return (true, null);
    }

    private static async Task<(bool Success, string? Error)> DownloadRuntimeAsync(
        HttpClient http, string aiDir, Action<int>? onProgress, CancellationToken ct)
    {
        string tempZip = Path.Combine(aiDir, $".llama-runtime-{Guid.NewGuid():N}.zip");
        string? lastError = null;
        try
        {
            foreach (string url in RuntimeUrls)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await DownloadFileAsync(http, url, tempZip, onProgress, TimeSpan.FromMinutes(3), ct);
                    using var archive = ZipFile.OpenRead(tempZip);
                    int extracted = 0;
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name) || !entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string dest = Path.Combine(aiDir, entry.Name);
                        entry.ExtractToFile(dest, overwrite: true);
                        extracted++;
                    }

                    if (extracted > 0 && IsRuntimeComplete(aiDir))
                        return (true, null);

                    lastError = "运行库压缩包中缺少必要 DLL（llama.dll / ggml.dll / libomp.dll）。";
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    lastError = ex.Message;
                }
            }
            return (false, $"下载推理引擎失败：{lastError ?? "网络连接失败"}");
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
        }
    }

    private static async Task<(bool Success, string? Error)> DownloadModelAsync(
        HttpClient http, string aiDir, string modelFileName, Action<int>? onProgress, CancellationToken ct)
    {
        string destPath = Path.Combine(aiDir, modelFileName);
        string tempPath = Path.Combine(aiDir, $".{modelFileName}.{Guid.NewGuid():N}.part");
        string? lastError = null;
        try
        {
            foreach (string url in DefaultModelUrls)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await DownloadFileAsync(http, url, tempPath, onProgress, TimeSpan.FromMinutes(20), ct);
                    if (!ValidateGgufMagic(tempPath))
                    {
                        lastError = "下载的模型文件头校验失败（可能被镜像拦截）。";
                        continue;
                    }

                    File.Move(tempPath, destPath, overwrite: true);
                    return (true, null);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    lastError = ex.Message;
                }
            }
            return (false, $"下载中文小模型失败：{lastError ?? "网络连接失败"}");
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    private static async Task DownloadFileAsync(
        HttpClient http, string url, string destPath, Action<int>? onProgress, TimeSpan timeout, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);

        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linked.Token);
        response.EnsureSuccessStatusCode();

        long total = response.Content.Headers.ContentLength ?? -1;
        long downloaded = 0;
        int lastPct = -1;

        await using var src = await response.Content.ReadAsStreamAsync(linked.Token);
        await using var dst = File.Create(destPath);
        byte[] buffer = new byte[131072];
        int read;
        while ((read = await src.ReadAsync(buffer, linked.Token)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), linked.Token);
            downloaded += read;
            if (total > 0)
            {
                int pct = (int)Math.Clamp(downloaded * 100.0 / total, 0, 99);
                if (pct != lastPct)
                {
                    lastPct = pct;
                    onProgress?.Invoke(pct);
                }
            }
        }
        onProgress?.Invoke(100);
    }

    public static bool IsRuntimeComplete(string aiDir) =>
        File.Exists(Path.Combine(aiDir, "llama.dll")) &&
        File.Exists(Path.Combine(aiDir, "ggml.dll")) &&
        File.Exists(Path.Combine(aiDir, "ggml-base.dll")) &&
        File.Exists(Path.Combine(aiDir, "libomp.dll"));
}
