using System.Security.Cryptography;
using System.Text.Json;

namespace Nhot.Core;

public record Release(Version Version, string Url, string Sha256);

/// <summary>Looks for a newer version in the download folder of a GitHub repository ("owner/name").</summary>
public class Updates(HttpClient http, string repo, Version mine)
{
    public bool Possible => repo.Length > 0;
    string Folder => $"https://raw.githubusercontent.com/{repo}/main/tai-ve/";

    /// <summary>The newest version, if it is newer than this one. ban-moi.json next to the installer names it: {"version":"1.2.3","sha256":"..."}.</summary>
    public async Task<Release?> Check(CancellationToken stop = default)
    {
        using var r = await http.GetAsync(Folder + "ban-moi.json", stop);
        if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // nothing there yet
        r.EnsureSuccessStatusCode();
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(stop));
        var sum = d.RootElement.GetProperty("sha256").GetString() ?? "";
        return Version.TryParse(d.RootElement.GetProperty("version").GetString(), out var v) && v > mine && sum.Length == 64 ? new(v, Folder + "NhotSetup.exe", sum) : null;
    }

    /// <summary>Downloads the installer. Throws when what arrives is not the file that was announced.</summary>
    public async Task<string> Fetch(Release r, string folder, CancellationToken stop = default)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"NhotSetup-{r.Version}.exe");
        var bytes = await http.GetByteArrayAsync(r.Url, stop);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("the download is damaged");
        await System.IO.File.WriteAllBytesAsync(path, bytes, stop);
        return path;
    }
}
