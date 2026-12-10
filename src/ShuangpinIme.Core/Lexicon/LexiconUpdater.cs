using System.Net.Http;

namespace ShuangpinIme.Core.Lexicon;

public sealed record DictUpdateResult(bool Success, int UpdatedFiles, string Message);

/// <summary>
/// Downloads & updates open-source rime-ice (雾凇拼音) dictionaries in the background with CDN fallback.
/// </summary>
public static class LexiconUpdater
{
    private const string RimeGrammarUrl = "https://github.com/amzxyz/rime-wanxiang-data/releases/download/LTS/wanxiang-lts-zh-hans.gram";
    private const long MaxGrammarBytes = 512L * 1024 * 1024;

    private static readonly (string FileName, string[] Urls)[] Sources =
    [
        (
            "8105.dict.yaml",
            [
                "https://cdn.jsdelivr.net/gh/iDvel/rime-ice@main/cn_dicts/8105.dict.yaml",
                "https://raw.githubusercontent.com/iDvel/rime-ice/main/cn_dicts/8105.dict.yaml"
            ]
        ),
        (
            "base.dict.yaml",
            [
                "https://cdn.jsdelivr.net/gh/iDvel/rime-ice@main/cn_dicts/base.dict.yaml",
                "https://raw.githubusercontent.com/iDvel/rime-ice/main/cn_dicts/base.dict.yaml"
            ]
        ),
        (
            "ext.dict.yaml",
            [
                "https://cdn.jsdelivr.net/gh/iDvel/rime-ice@main/cn_dicts/ext.dict.yaml",
                "https://raw.githubusercontent.com/iDvel/rime-ice/main/cn_dicts/ext.dict.yaml"
            ]
        )
    ];

    public static async Task<DictUpdateResult> UpdateRimeIceAsync(string dictsDirectory, CancellationToken ct = default)
    {
        Directory.CreateDirectory(dictsDirectory);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ShuangpinIme/1.0");

        int updated = 0;
        var errors = new List<string>();

        foreach (var (fileName, urls) in Sources)
        {
            ct.ThrowIfCancellationRequested();
            string destPath = Path.Combine(dictsDirectory, fileName);
            string tmpPath = $"{destPath}.{Guid.NewGuid():N}.tmp";
            bool downloaded = false;
            string? lastError = null;

            foreach (var url in urls)
            {
                try
                {
                    using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (!resp.IsSuccessStatusCode)
                    {
                        lastError = $"HTTP {(int)resp.StatusCode}";
                        continue;
                    }

                    await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                    await using (var dst = File.Create(tmpPath))
                    {
                        await src.CopyToAsync(dst, ct);
                    }

                    // Basic sanity validation
                    var fi = new FileInfo(tmpPath);
                    if (fi.Length > 1024)
                    {
                        ct.ThrowIfCancellationRequested();
                        File.Move(tmpPath, destPath, overwrite: true);
                        updated++;
                        downloaded = true;
                        break;
                    }
                    lastError = "文件内容为空或不完整";
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    lastError = ex.Message;
                }
                finally
                {
                    if (File.Exists(tmpPath))
                    {
                        try { File.Delete(tmpPath); } catch { }
                    }
                }
            }

            if (!downloaded)
                errors.Add($"{fileName}: {lastError ?? "下载失败"}");
        }

        string summary = $"已更新 {updated}/{Sources.Length} 个雾凇拼音词库文件。";
        if (errors.Count > 0)
            summary += $"\n{string.Join("\n", errors)}";
        return new DictUpdateResult(errors.Count == 0, updated, summary);
    }

    public static async Task<DictUpdateResult> DownloadRimeGrammarAsync(string dictsDirectory, NgramLanguageModel model,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(dictsDirectory);
        string path = Path.Combine(dictsDirectory, RimeGrammarModel.FileName);
        string stagedPath = $"{path}.{Guid.NewGuid():N}.tmp";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(8));
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XiaoShuangImePLUS");
        try
        {
            using var response = await http.GetAsync(RimeGrammarUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            long? expectedLength = response.Content.Headers.ContentLength;
            if (expectedLength > MaxGrammarBytes)
                return new DictUpdateResult(false, 0, "语法模型超过 512 MB 下载上限。");

            long length = 0;
            await using (var from = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var to = File.Create(stagedPath))
            {
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = await from.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    length += read;
                    if (length > MaxGrammarBytes)
                        return new DictUpdateResult(false, 0, "语法模型超过 512 MB 下载上限。");
                    await to.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                }
            }

            ct.ThrowIfCancellationRequested();
            if ((expectedLength.HasValue && length != expectedLength.Value) || !model.InstallRimeGrammar(stagedPath, path))
                return new DictUpdateResult(false, 0, "下载的万象语法模型不完整或格式不受支持。");

            return new DictUpdateResult(true, 1, "已启用万象离线语法模型。整句解码将在本地使用语法搭配数据。");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new DictUpdateResult(false, 0, "下载万象语法模型超时，请重试。");
        }
        finally
        {
            try { File.Delete(stagedPath); } catch { }
        }
    }
}
