using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class AntigravityLocalization
{
    private const string LegacyReleaseRoot = "https://github.com/Ace2025001/antigravity-desktop-zhcn/releases/";
    private const string CommunityReleases = "https://api.github.com/repos/antigravity-cn-community/Antigravity-Chinese-Localization/releases";
    private const string CommunityReleaseRoot = "https://github.com/antigravity-cn-community/Antigravity-Chinese-Localization/releases/";
    private const string CommunityAsset = "app.asar";
    private const string EngineMarker = "// Antigravity 2.0 Chinese Localization Engine";
    private const int EntryLimit = 4 * 1024 * 1024;
    private const int MetadataLimit = 1024 * 1024;
    private const long ArchiveLimit = 256L * 1024 * 1024;
    // 早期安装记录缺少发行包信息，恢复时仍使用原来的固定版本。
    private static readonly Package Legacy = new Package("v3.1.9",
        "sha256:20b4bd349e08a99da40836a7225025d14acbf2f10ee4e2cf867bb9761067e2be", 73615348, false);
    private const string PackageRoot = "antigravity汉化包/";
    private const string Language = PackageRoot + "语言包/";
    private const string Runtime = PackageRoot + "win启动/配套程序/";
    private readonly string cache;

    internal AntigravityLocalization(string cache)
    {
        this.cache = Path.GetFullPath(cache);
    }

    internal static AntigravityLocalization ForCurrentUser()
    {
        return new AntigravityLocalization(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AIProxyLauncher", "AntigravityZhcn"));
    }

    private string LegacyCache { get { return Path.Combine(cache, Legacy.Tag); } }

    private static string InstallStateFile
    {
        get
        {
            string root = Environment.GetEnvironmentVariable("AGY_ZHCN_STATE_DIR");
            if (string.IsNullOrWhiteSpace(root))
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AntigravityZhcn");
            return Path.Combine(root, "install-state.json");
        }
    }

    internal bool RestoreNeedsProxy(string exe)
    {
        InstallMetadata state = ReadLegacyState(exe);
        if (state == null || !string.Equals(HashFile(AsarPath(exe)), state.patchedAsarSha256, StringComparison.OrdinalIgnoreCase))
            return false;
        Package package = LegacyPackage(state);
        return !IsVerifiedPackage(PackagePath(package), package);
    }

    internal string Apply(string exe, string proxy, bool install, IProgress<string> progress)
    {
        Directory.CreateDirectory(cache);
        using (FileStream operation = AcquireLock())
        {
            EnsureClosed(exe);
            string asar = AsarPath(exe);
            string hash = HashFile(asar);
            string records = CommunityRecords(asar);
            CommunityRecord community = ReadCommunityRecord(records, hash);
            InstallMetadata legacy = ReadLegacyState(exe);
            if (legacy != null && !string.Equals(legacy.patchedAsarSha256, hash, StringComparison.OrdinalIgnoreCase))
                legacy = null;
            if (install)
                return InstallCommunity(exe, asar, hash, records, community, legacy, proxy, progress);
            if (community != null)
            {
                progress.Report("正在校验备份并恢复英文…");
                ReplaceAsar(exe, asar, hash, BackupPath(records, community.originalHash), community.originalHash);
                return community.tag;
            }
            if (legacy != null)
                return RestoreLegacy(exe, proxy, progress, legacy);
            throw new InvalidOperationException("没有找到与当前 Antigravity 安装匹配的汉化记录。");
        }
    }

    private string RestoreLegacy(string exe, string proxy, IProgress<string> progress, InstallMetadata state)
    {
        Package package = LegacyPackage(state);
        string archive = PackagePath(package);
        if (!IsVerifiedPackage(archive, package))
            DownloadPackage(archive, proxy, progress, package);
        string staging = Path.Combine(cache, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            progress.Report("正在校验旧版汉化的原版备份…");
            ExtractWindowsPackage(staging, archive, package);
            EnsureClosed(exe);
            RunBridge(staging, exe, package);
            return package.Tag;
        }
        finally
        {
            // 只清理本次生成的运行目录，保留安装状态与备份。
            try { Directory.Delete(staging, true); }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
    }

    private string InstallCommunity(string exe, string asar, string hash, string records, CommunityRecord community,
        InstallMetadata legacy, string proxy, IProgress<string> progress)
    {
        // 兼容早期曾整体替换资源的安装记录，始终以原版备份为准。
        string version = ReadAsarVersion(community == null ? asar : BackupPath(records, community.originalHash));
        if (community == null && legacy == null &&
            (ReadAsarText(asar, "dist/preload.js", true).Contains("Antigravity 2.0 Chinese Localization Engine") ||
             ReadAsarText(asar, "dist/customScheme.js", true).Contains("agy_zhcn_ui_main.js")))
            throw new InvalidOperationException("检测到缺少安装记录的汉化，请先用原汉化工具恢复英文。");

        progress.Report("正在查找适配 Antigravity " + version + " 的社区汉化包…");
        Package package = FindCommunityPackage(version, proxy, progress);
        if (package.ClientVersion != version)
            progress.Report("保留客户端 " + version + "，仅使用 " + package.Tag + " 的界面翻译。");
        string patch = PackagePath(package);
        if (!IsVerifiedPackage(patch, package))
            DownloadPackage(patch, proxy, progress, package);
        if (ReadAsarVersion(patch) != package.ClientVersion)
            throw new IOException("社区汉化包内部版本与发布标签 " + package.Tag + " 不一致，已停止安装。");
        if (hash == package.Hash && community == null)
            throw new InvalidOperationException("当前已是社区汉化，但缺少原版备份记录，请先用原汉化工具恢复英文。");

        string originalHash = community == null ? hash : community.originalHash;
        if (legacy != null)
        {
            if (!IsHash(legacy.originalAsarSha256))
                throw new IOException("旧版汉化的原版备份记录无效。");
            originalHash = legacy.originalAsarSha256.ToLowerInvariant();
            RestoreLegacy(exe, proxy, progress, legacy);
            hash = originalHash;
        }

        Directory.CreateDirectory(records);
        string backup = BackupPath(records, originalHash);
        if (community == null && !File.Exists(backup))
        {
            string pending = SiblingTempPath(backup);
            try
            {
                CopyVerified(asar, pending, originalHash);
                File.Move(pending, backup);
            }
            finally { File.Delete(pending); }
        }
        if (HashFile(backup) != originalHash)
            throw new IOException("原版资源备份校验失败，已停止安装。");
        if (ReadAsarVersion(backup) != version)
            throw new IOException("原版备份的客户端版本不一致，已停止安装。");

        string localized = null;
        try
        {
            string targetHash = package.Hash;
            if (package.ClientVersion != version)
            {
                // 跨版本时绝不安装其他版本的整包。每次从原版生成，避免重复叠加翻译。
                localized = SiblingTempPath(backup);
                progress.Report("正在为 Antigravity " + version + " 合并 " + package.Tag + " 的界面翻译…");
                targetHash = BuildLocalizedAsar(backup, originalHash, patch, package, localized);
                patch = localized;
            }
            if (ReadAsarVersion(patch) != version)
                throw new IOException("汉化后的资源与原版客户端版本不一致，已停止安装。");
            if (hash != targetHash)
                InstallAsar(exe, asar, hash, records, originalHash, patch, targetHash, package.Tag, progress);
            return package.Tag;
        }
        finally { if (localized != null) File.Delete(localized); }
    }

    private static void InstallAsar(string exe, string asar, string hash, string records, string originalHash,
        string patch, string targetHash, string tag, IProgress<string> progress)
    {
        // 记录以实际资源的哈希为键，在替换前写好，意外退出时只会命中已生效的版本。
        string record = Path.Combine(records, targetHash + ".json");
        string next = SiblingTempPath(record);
        try
        {
            File.WriteAllText(next, new JavaScriptSerializer().Serialize(new CommunityRecord
                { tag = tag, originalHash = originalHash }), Encoding.UTF8);
            if (File.Exists(record))
                File.Replace(next, record, null);
            else
                File.Move(next, record);
            progress.Report("正在安装社区汉化 " + tag + "…");
            ReplaceAsar(exe, asar, hash, patch, targetHash);
        }
        finally { File.Delete(next); }
    }

    private static void ReplaceAsar(string exe, string asar, string currentHash, string source, string sourceHash)
    {
        string pending = SiblingTempPath(asar);
        try
        {
            CopyVerified(source, pending, sourceHash);
            if (HashFile(asar) != currentHash)
                throw new IOException("Antigravity 资源在准备期间发生变化，请重试。");
            EnsureClosed(exe);
            File.Replace(pending, asar, null);
            if (HashFile(asar) != sourceHash)
                throw new IOException("替换后的 Antigravity 资源校验失败。");
        }
        finally { File.Delete(pending); }
    }

    private static string SiblingTempPath(string target)
    {
        // 保持同目录原子替换，并避免在哈希文件名之后继续增加路径长度。
        return Path.Combine(Path.GetDirectoryName(target), Path.GetRandomFileName());
    }

    private static void CopyVerified(string source, string target, string hash)
    {
        File.Copy(source, target);
        if (HashFile(target) != hash)
            throw new IOException("暂存的 Antigravity 资源校验失败。");
    }

    private static void EnsureClosed(string exe)
    {
        if (LaunchTarget.DesktopIsRunning(Service.All[0], exe))
            throw new InvalidOperationException("请先彻底退出 Antigravity，再进行汉化或恢复。");
    }

    private static string AsarPath(string exe)
    {
        return Path.Combine(Path.GetDirectoryName(exe), "resources", "app.asar");
    }

    private string CommunityRecords(string asar)
    {
        using (var key = new MemoryStream(Encoding.UTF8.GetBytes(Path.GetFullPath(asar).ToUpperInvariant())))
            return Path.Combine(cache, "community-backups", HashStream(key));
    }

    private static string BackupPath(string records, string hash)
    {
        return Path.Combine(records, hash + ".original.asar");
    }

    private static CommunityRecord ReadCommunityRecord(string records, string hash)
    {
        string path = Path.Combine(records, hash + ".json");
        if (!File.Exists(path))
            return null;
        var state = new JavaScriptSerializer().Deserialize<CommunityRecord>(File.ReadAllText(path, Encoding.UTF8));
        if (state == null || !IsHash(state.originalHash) || state.originalHash == hash || string.IsNullOrEmpty(state.tag))
            throw new IOException("社区汉化的恢复记录无效。");
        return state;
    }

    private static string HashFile(string path)
    {
        using (FileStream stream = File.OpenRead(path))
            return HashStream(stream);
    }

    private static string HashStream(Stream stream)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static bool IsHash(string value)
    {
        return value != null && Regex.IsMatch(value, @"\A[0-9a-fA-F]{64}\z");
    }

    private static string ReadAsarVersion(string path)
    {
        var package = new JavaScriptSerializer().Deserialize<AsarPackage>(ReadAsarText(path, "package.json"));
        if (package == null || package.version == null || !Regex.IsMatch(package.version, @"\A[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}\z"))
            throw new IOException("无法确认 Antigravity 客户端版本。");
        return package.version;
    }

    private static Dictionary<string, object> ReadAsarHeader(BinaryReader reader)
    {
        // Electron ASAR 的文件偏移从序列化文件表末尾开始。
        if (reader.BaseStream.Length < 16 || reader.ReadUInt32() != 4)
            throw new IOException("Antigravity 应用资源格式无效。");
        uint headerSize = reader.ReadUInt32();
        reader.ReadUInt32();
        uint jsonSize = reader.ReadUInt32();
        long start = 8L + headerSize;
        if (headerSize < 8 || headerSize > MetadataLimit || jsonSize > headerSize - 8 || start > reader.BaseStream.Length)
            throw new IOException("Antigravity 应用资源文件表无效。");
        var table = new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(reader.ReadBytes((int)jsonSize)))
            as Dictionary<string, object>;
        if (table == null)
            throw new IOException("Antigravity 应用资源文件表无效。");
        reader.BaseStream.Position = start;
        return table;
    }

    private static Dictionary<string, object> FindAsarEntry(Dictionary<string, object> table, string entry, bool optional)
    {
        foreach (string name in entry.Split('/'))
        {
            object children, item;
            if (table == null || !table.TryGetValue("files", out children) ||
                !(children is Dictionary<string, object>) || !((Dictionary<string, object>)children).TryGetValue(name, out item))
            {
                if (optional)
                    return null;
                throw new IOException("Antigravity 应用资源缺少 " + entry + "。");
            }
            table = item as Dictionary<string, object>;
        }
        if (table == null)
            throw new IOException("Antigravity 应用资源条目无效。");
        return table;
    }

    private static byte[] ReadAsarEntry(BinaryReader reader, long start, Dictionary<string, object> entry)
    {
        object position, size;
        long offset;
        if (!entry.TryGetValue("offset", out position) || !long.TryParse(position as string, out offset) ||
            offset < 0 || offset > reader.BaseStream.Length - start || !entry.TryGetValue("size", out size) ||
            !(size is int) || (int)size < 0 || (int)size > EntryLimit || (int)size > reader.BaseStream.Length - start - offset)
            throw new IOException("Antigravity 应用资源条目无效。");
        reader.BaseStream.Position = start + offset;
        return reader.ReadBytes((int)size);
    }

    private static string ReadAsarText(string path, string entry, bool optional = false)
    {
        using (var reader = new BinaryReader(File.OpenRead(path)))
        {
            var file = FindAsarEntry(ReadAsarHeader(reader), entry, optional);
            return file == null ? "" : Encoding.UTF8.GetString(ReadAsarEntry(reader, reader.BaseStream.Position, file));
        }
    }

    private static byte[] ExtractTranslationEngine(string patch)
    {
        string script = ReadAsarText(patch, "dist/preload.js");
        string begin = EngineMarker + " Enhanced";
        string end = EngineMarker + " End";
        int index = script.IndexOf(begin, StringComparison.Ordinal);
        if (index < 0 || (index > 0 && script[index - 1] != '\n') ||
            script.LastIndexOf(begin, StringComparison.Ordinal) != index || !script.TrimEnd().EndsWith(end, StringComparison.Ordinal))
            throw new IOException("无法单独提取社区界面翻译，已保留原客户端。");
        string engine = script.Substring(index).TrimEnd();
        if (!engine.Substring(begin.Length).TrimStart().StartsWith("(function() {", StringComparison.Ordinal) ||
            !engine.Contains("const dictionary = {") || !engine.Contains("window.__agyDomTranslatorInitialized") ||
            !engine.Contains("startObserver();") || engine.IndexOf(end, StringComparison.Ordinal) != engine.Length - end.Length)
            throw new IOException("社区界面翻译结构不兼容，已停止安装。");
        return Encoding.UTF8.GetBytes("\n;\n" + engine + "\n");
    }

    private static string BuildLocalizedAsar(string backup, string originalHash, string patch, Package package, string target)
    {
        // 生成期间保持只读句柄，保证参与合并的文件就是通过校验的原版和汉化包。
        using (var source = File.OpenRead(backup))
        using (var verified = File.OpenRead(patch))
        using (var reader = new BinaryReader(source))
        using (var additions = new MemoryStream())
        {
            if (HashStream(source) != originalHash || !HasExpectedHash(verified, package))
                throw new IOException("原版资源或汉化包发生变化，已停止安装。");
            byte[] engine = ExtractTranslationEngine(patch);
            source.Position = 0;
            var table = ReadAsarHeader(reader);
            long start = source.Position;
            // 保留原数据区及所有其他条目的偏移，只让预加载脚本指向追加的本机脚本和翻译引擎。
            foreach (string name in new[] { "dist/preload.js", "dist/ideInstall/wizardPreload.js" })
            {
                var entry = FindAsarEntry(table, name, name != "dist/preload.js");
                if (entry == null)
                    continue;
                byte[] original = ReadAsarEntry(reader, start, entry);
                if (original.Length == 0 || original.Length + engine.Length > EntryLimit ||
                    Encoding.UTF8.GetString(original).Contains(EngineMarker))
                    throw new IOException("原版预加载脚本不适合合并界面翻译，已停止安装。");
                byte[] localized = original.Concat(engine).ToArray();
                string digest;
                using (var content = new MemoryStream(localized))
                    digest = HashStream(content);
                entry["offset"] = (source.Length - start + additions.Length).ToString(System.Globalization.CultureInfo.InvariantCulture);
                entry["size"] = localized.Length;
                // 脚本限制为一个 4 MiB 分块，整文件摘要同时也是唯一的分块摘要。
                entry["integrity"] = new { algorithm = "SHA256", hash = digest, blockSize = EntryLimit, blocks = new[] { digest } };
                additions.Write(localized, 0, localized.Length);
            }

            byte[] json = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(table));
            int padding = (4 - json.Length % 4) % 4;
            int headerSize = 8 + json.Length + padding;
            if (headerSize > MetadataLimit || 8L + headerSize + source.Length - start + additions.Length > ArchiveLimit)
                throw new IOException("合并后的客户端资源超出预期大小。");
            using (var writer = new BinaryWriter(new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)))
            {
                // ASAR 的两层 Pickle 头均为小端整数，文件表按四字节对齐。
                writer.Write(4);
                writer.Write(headerSize);
                writer.Write(headerSize - 4);
                writer.Write(json.Length);
                writer.Write(json);
                writer.Write(new byte[padding]);
                source.Position = start;
                source.CopyTo(writer.BaseStream);
                additions.WriteTo(writer.BaseStream);
                writer.Flush();
                writer.BaseStream.Position = 0;
                return HashStream(writer.BaseStream);
            }
        }
    }

    private FileStream AcquireLock()
    {
        // 与此前固定版本的启动器共用锁，两个测试版同时运行时只允许一次修改。
        Directory.CreateDirectory(LegacyCache);
        try { return new FileStream(Path.Combine(LegacyCache, "operation.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
        catch (IOException error) { throw new InvalidOperationException("另一项 Antigravity 汉化操作正在进行。", error); }
    }

    private static Package FindCommunityPackage(string version, string proxy, IProgress<string> progress)
    {
        if (string.IsNullOrWhiteSpace(proxy))
            throw new InvalidOperationException("请先启动本地代理，再查询匹配的汉化包。");
        try { return SelectCommunityPackage(version, ReadCommunityPages(proxy)); }
        catch (ReleaseApiLimitedException)
        {
            // 即使在翻页途中受限，也从第一页重新匹配，避免遗漏更合适的版本。
            progress.Report("GitHub 接口访问受限，正在通过社区发布页查询汉化包…");
            Package package = SelectCommunityPackage(version, ReadReleaseWebPages(proxy, progress));
            string assets = ReadReleaseText(CreateRequest(new Uri(CommunityReleaseRoot + "expanded_assets/" + package.Tag), proxy));
            VerifyWebAsset(package, assets);
            return package;
        }
    }

    private sealed class ReleaseApiLimitedException : IOException {}

    private static void VerifyWebAsset(Package package, string assets)
    {
        // 按完整下载路径定位附件，只核对同一行内的摘要，避免误用 app.asar.ready 等附件。
        string path = new Uri(CommunityReleaseRoot + "download/" + package.Tag + "/" + CommunityAsset).AbsolutePath;
        foreach (Match row in Regex.Matches(assets, @"<li\b[^>]*>.*?</li>", RegexOptions.Singleline))
        {
            if (!row.Value.Contains("href=\"" + path + "\""))
                continue;
            Match digest = Regex.Match(row.Value, @">\s*sha256:([0-9a-fA-F]{64})\s*<");
            if (digest.Success && string.Equals(digest.Groups[1].Value, package.Hash, StringComparison.OrdinalIgnoreCase))
                return;
            break;
        }
        throw new IOException("无法核对社区发布页与 GitHub 附件的 SHA-256，已停止安装。");
    }

    private static IEnumerable<ReleaseMetadata[]> ReadReleaseWebPages(string proxy, IProgress<string> progress)
    {
        string root = CommunityReleaseRoot.TrimEnd('/');
        for (int page = 1; ; page++)
        {
            if (page > 1)
                progress.Report("正在查找匹配的社区汉化包（发布页第 " + page + " 页）…");
            var request = CreateRequest(new Uri(root + "?page=" + page), proxy);
            request.Headers[HttpRequestHeader.AcceptLanguage] = "en";
            string html = ReadReleaseText(request);
            yield return ParseReleasePage(html);
            if (!html.Contains("rel=\"next\"") || !html.Contains("/releases?page=" + (page + 1) + "\""))
                yield break;
        }
    }

    private static ReleaseMetadata[] ParseReleasePage(string html)
    {
        var releases = new List<ReleaseMetadata>();
        // 每个发布区块单独提取 app.asar 所在行的精确字节数和摘要，不使用网页上的四舍五入大小。
        foreach (Match section in Regex.Matches(html, @"<section\b[^>]*\bid=""release-([^""]+)""[^>]*>(.*?)</section>", RegexOptions.Singleline))
        {
            string tag = section.Groups[1].Value;
            string body = section.Groups[2].Value;
            if (!Package.IsValidTag(tag) || Regex.IsMatch(body, @">\s*(Pre-release|Draft)\s*<", RegexOptions.IgnoreCase) ||
                !body.Contains(CommunityReleaseRoot + "expanded_assets/" + tag + "\""))
                continue;
            Match row = Regex.Match(body, @"<code>app\.asar</code></strong></td>\s*" +
                @"<td\b[^>]*>[^<]*\(([0-9,]+) 字节\)</td>\s*<td\b[^>]*><code>([0-9a-fA-F]{64})</code></td>");
            long size;
            if (!row.Success || !long.TryParse(row.Groups[1].Value.Replace(",", ""), out size))
                continue;
            releases.Add(new ReleaseMetadata {
                tag_name = tag, draft = false, prerelease = false,
                assets = new[] { new ReleaseFile { name = CommunityAsset, state = "uploaded", size = size,
                    digest = "sha256:" + row.Groups[2].Value } }
            });
        }
        return releases.ToArray();
    }

    private static IEnumerable<ReleaseMetadata[]> ReadCommunityPages(string proxy)
    {
        const int pageSize = 20;
        for (int page = 1; ; page++)
        {
            var address = new Uri(CommunityReleases + "?per_page=" + pageSize + "&page=" + page);
            ReleaseMetadata[] releases = ReadReleases(address, proxy);
            yield return releases;
            if (releases.Length < pageSize)
                yield break;
        }
    }

    private static Package SelectCommunityPackage(string version, IEnumerable<ReleaseMetadata[]> pages)
    {
        Package latest = null;
        foreach (ReleaseMetadata[] releases in pages)
        {
            // 优先匹配客户端。只有翻完所有页仍未匹配时，才使用版本号最高的正式包。
            foreach (ReleaseMetadata release in releases.Where(item => item != null && item.draft == false &&
                item.prerelease == false && item.assets != null && Package.IsValidTag(item.tag_name))
                .OrderByDescending(item => new Version(item.tag_name.Substring(1))))
            {
                ReleaseFile asset = release.assets.FirstOrDefault(file => file != null &&
                    file.name == CommunityAsset && file.state == "uploaded" && file.size > 0 &&
                    file.size <= ArchiveLimit && file.digest != null && file.digest.StartsWith("sha256:", StringComparison.Ordinal) &&
                    IsHash(file.digest.Substring(7)));
                if (asset == null)
                    continue;
                var package = new Package(release.tag_name, asset.digest, asset.size, true);
                if (package.ClientVersion == version)
                    return package;
                if (latest == null || package.ReleaseVersion > latest.ReleaseVersion)
                    latest = package;
            }
        }
        if (latest == null)
            throw new InvalidOperationException("未找到可校验的社区正式汉化包，无法汉化 Antigravity " + version + "。");
        return latest;
    }

    private static ReleaseMetadata[] ReadReleases(Uri address, string proxy)
    {
        var request = CreateRequest(address, proxy);
        request.Accept = "application/vnd.github+json";
        request.Headers["X-GitHub-Api-Version"] = "2022-11-28";
        string text = ReadReleaseText(request);
        ReleaseMetadata[] releases;
        try { releases = new JavaScriptSerializer().Deserialize<ReleaseMetadata[]>(text); }
        catch (ArgumentException error) { throw new IOException("GitHub 汉化包发布信息格式无效。", error); }
        if (releases == null)
            throw new IOException("GitHub 汉化包发布列表无效。");
        return releases;
    }

    private static string ReadReleaseText(HttpWebRequest request)
    {
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (var response = GetGitHubResponse(request, "查询社区汉化版本"))
        using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
        {
            if (response.StatusCode != HttpStatusCode.OK)
                throw new IOException("GitHub 未返回正式版列表。");
            var text = new char[MetadataLimit + 1];
            int length = reader.ReadBlock(text, 0, text.Length);
            if (length > MetadataLimit)
                throw new IOException("汉化包发布信息超出预期大小。");
            return new string(text, 0, length);
        }
    }

    private static InstallMetadata ReadLegacyState(string exe)
    {
        if (!File.Exists(InstallStateFile))
            return null;
        var state = new JavaScriptSerializer().Deserialize<InstallMetadata>(File.ReadAllText(InstallStateFile, Encoding.UTF8));
        return state != null && state.status == "installed" &&
            string.Equals(state.installRoot, Path.GetDirectoryName(exe), StringComparison.OrdinalIgnoreCase) ? state : null;
    }

    private static Package LegacyPackage(InstallMetadata state)
    {
        // 恢复只使用安装时的工具版本，避免新版变更恢复协议。
        var installed = state.launcherRelease;
        return installed == null ? Legacy : new Package(installed.tag, installed.digest, installed.size, false);
    }

    private string PackagePath(Package package)
    {
        if (package.Community)
            return Path.Combine(cache, "community", package.Tag + "-" + package.Hash.Substring(0, 16), CommunityAsset);
        if (package.Tag == Legacy.Tag && package.Hash == Legacy.Hash && package.Size == Legacy.Size)
            return Path.Combine(LegacyCache, "upstream.zip");
        return Path.Combine(cache, package.Tag + "-" + package.Hash.Substring(0, 16), "upstream.zip");
    }

    private static bool IsVerifiedPackage(string file, Package package)
    {
        if (!File.Exists(file) || new FileInfo(file).Length != package.Size)
            return false;
        using (FileStream stream = File.OpenRead(file))
            return HasExpectedHash(stream, package);
    }

    private static bool HasExpectedHash(Stream stream, Package package)
    {
        return HashStream(stream) == package.Hash;
    }

    private static HttpWebRequest CreateRequest(Uri address, string proxy)
    {
        var request = (HttpWebRequest)WebRequest.Create(address);
        request.Proxy = new WebProxy(proxy);
        request.UserAgent = "AIProxyLauncher-Zhcn";
        request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
        request.AllowAutoRedirect = false;
        request.Timeout = 20000;
        request.ReadWriteTimeout = 20000;
        return request;
    }

    private static HttpWebResponse OpenAsset(Package package, string proxy)
    {
        string root = package.Community ? CommunityReleaseRoot : LegacyReleaseRoot;
        string asset = package.Community ? CommunityAsset : "Antigravity-Windows+Mac.zip";
        var address = new Uri(root + "download/" + package.Tag + "/" + Uri.EscapeDataString(asset));
        for (int count = 0; count < 5; count++)
        {
            var response = GetGitHubResponse(CreateRequest(address, proxy), "下载汉化包");
            if (response.StatusCode == HttpStatusCode.OK)
                return response;
            string location = response.Headers[HttpResponseHeader.Location];
            response.Dispose();
            Uri next;
            // 资产下载跟随 GitHub 的 HTTPS CDN 跳转，拒绝离开官方资产域。
            if (location == null || !Uri.TryCreate(address, location, out next) ||
                next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
                !(next.Host == "release-assets.githubusercontent.com" || next.Host == "objects.githubusercontent.com"))
                throw new IOException("GitHub 的汉化包下载地址不在预期范围内。");
            address = next;
        }
        throw new IOException("汉化包下载重定向次数过多。");
    }

    private static HttpWebResponse GetGitHubResponse(HttpWebRequest request, string stage)
    {
        try { return (HttpWebResponse)request.GetResponse(); }
        catch (WebException error)
        {
            using (var response = error.Response as HttpWebResponse)
            {
                if (request.RequestUri.Host == "api.github.com" && response != null &&
                    (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429))
                    throw new ReleaseApiLimitedException();
                throw RequestError(stage, request.RequestUri, error, response);
            }
        }
    }

    private static IOException RequestError(string stage, Uri address, WebException error, HttpWebResponse response)
    {
        // 只显示失败阶段和域名，避免把 CDN 的临时签名链接写入提示。
        string detail = response == null ? error.Status.ToString() : "HTTP " + (int)response.StatusCode;
        return new IOException(stage + "失败（" + address.Host + "，" + detail + "）。请检查共享代理或切换代理节点后重试。", error);
    }

    private static void DownloadPackage(string archive, string proxy, IProgress<string> progress, Package package)
    {
        if (proxy == null)
            throw new InvalidOperationException("需要下载或重新校验汉化包，请启动本地代理后重试。");
        Directory.CreateDirectory(Path.GetDirectoryName(archive));
        string pending = archive + ".download";
        try
        {
            progress.Report("正在通过共享代理下载 " + package.Tag + " 汉化包…");
            using (var response = OpenAsset(package, proxy))
            using (Stream input = response.GetResponseStream())
            using (var output = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                // 发行包版本和长度固定，下载中即限制大小，完成后才校验并启用。
                if (response.ContentLength >= 0 && response.ContentLength != package.Size)
                    throw new IOException("GitHub 返回的汉化包下载信息与预期不符。");
                var buffer = new byte[65536];
                int count;
                int lastPercent = 0;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + count > package.Size)
                        throw new IOException("汉化包超出预期大小。");
                    output.Write(buffer, 0, count);
                    int percent = (int)(output.Length * 100 / package.Size);
                    if (percent >= lastPercent + 8)
                    {
                        lastPercent = percent;
                        progress.Report("正在下载汉化包 " + percent + "%…");
                    }
                }
            }
            if (!IsVerifiedPackage(pending, package))
                throw new IOException("汉化包的 SHA-256 校验失败。");
            if (File.Exists(archive))
                File.Replace(pending, archive, null);
            else
                File.Move(pending, archive);
        }
        finally
        {
            if (File.Exists(pending))
                File.Delete(pending);
        }
    }

    private static void ExtractWindowsPackage(string staging, string archive, Package package)
    {
        string prefix = staging + Path.DirectorySeparatorChar;
        using (FileStream file = File.OpenRead(archive))
        {
            // 下载与执行时再次校验同一个只读句柄，避免解包时换入其他内容。
            if (file.Length != package.Size || !HasExpectedHash(file, package))
                throw new IOException("汉化包缓存校验失败。");
            file.Position = 0;
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                long totalBytes = 0;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (entry.Name.Length == 0 || !(entry.FullName.StartsWith(Language, StringComparison.Ordinal) ||
                        entry.FullName.StartsWith(Runtime, StringComparison.Ordinal)))
                        continue;
                    if (entry.Length > ArchiveLimit - totalBytes)
                        throw new IOException("解包后的 Windows 汉化组件超出预期大小。");
                    totalBytes += entry.Length;
                    string relative = entry.FullName.Substring(PackageRoot.Length).Replace('/', Path.DirectorySeparatorChar);
                    string full = Path.GetFullPath(Path.Combine(staging, relative));
                    if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || relative.Contains(":"))
                        throw new IOException("汉化包包含无效的解包路径。");
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    using (Stream input = entry.Open())
                    using (var output = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        input.CopyTo(output);
                }
            }
        }
    }

    private static void RunBridge(string staging, string exe, Package package)
    {
        string node = Path.Combine(staging, "win启动", "配套程序", "node.exe");
        string language = Path.Combine(staging, "语言包");
        string core = Path.Combine(language, "核心程序");
        string bridge = Path.Combine(core, "launcher-localization.mjs");
        if (!File.Exists(node) || !Directory.Exists(core))
            throw new IOException("汉化包缺少 Windows 运行时或核心文件。");
        using (Stream embedded = typeof(AntigravityLocalization).Assembly.GetManifestResourceStream("LocalizationBridge.mjs"))
        using (var target = new FileStream(bridge, FileMode.CreateNew, FileAccess.Write))
            embedded.CopyTo(target);

        var worker = new ProcessStartInfo(node, "\"" + bridge + "\" restore")
        {
            WorkingDirectory = core,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // 只给这次离线操作指定已定位的安装目录，不启动上游更新、翻译或快捷方式入口。
        worker.EnvironmentVariables["AGY_LANGUAGE_PACK"] = language;
        worker.EnvironmentVariables["AGY_INSTALL_PATH"] = Path.GetDirectoryName(exe);
        worker.EnvironmentVariables["AGY_LAUNCHER_RELEASE"] = new JavaScriptSerializer().Serialize(new InstalledRelease
        {
            tag = package.Tag, digest = "sha256:" + package.Hash, size = package.Size
        });
        worker.EnvironmentVariables["TEMP"] = staging;
        worker.EnvironmentVariables["TMP"] = staging;
        worker.EnvironmentVariables.Remove("NODE_OPTIONS");
        worker.EnvironmentVariables.Remove("NODE_PATH");
        using (Process process = Process.Start(worker))
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            Task.WaitAll(output, errors);
            if (process.ExitCode != 0)
            {
                string details = (errors.Result + "\n" + output.Result).Split('\n')
                    .Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith("启动器汉化：", StringComparison.Ordinal));
                throw new InvalidOperationException(details ?? "汉化组件运行失败，退出码 " + process.ExitCode + "。");
            }
        }
    }

    private sealed class Package
    {
        internal readonly string Tag, Hash;
        internal readonly long Size;
        internal readonly bool Community;
        internal readonly Version ReleaseVersion;
        // 前三段对应客户端，第四段仅表示汉化修订号。
        internal string ClientVersion { get { return ReleaseVersion.ToString(3); } }

        internal static bool IsValidTag(string tag)
        {
            return tag != null && Regex.IsMatch(tag, @"\Av[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}(\.[0-9]{1,6})?\z");
        }

        internal Package(string tag, string digest, long size, bool community)
        {
            if (!IsValidTag(tag) ||
                digest == null || !Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z") || size <= 0 || size > ArchiveLimit)
                throw new IOException("汉化包的版本、大小或 SHA-256 摘要无效。");
            Tag = tag;
            ReleaseVersion = new Version(tag.Substring(1));
            Hash = digest.Substring(7).ToLowerInvariant();
            Size = size;
            Community = community;
        }
    }

    private sealed class AsarPackage
    {
        public string version { get; set; }
    }

    private sealed class CommunityRecord
    {
        public string tag { get; set; }
        public string originalHash { get; set; }
    }

    private sealed class ReleaseMetadata
    {
        public string tag_name { get; set; }
        public bool? draft { get; set; }
        public bool? prerelease { get; set; }
        public ReleaseFile[] assets { get; set; }
    }

    private sealed class ReleaseFile
    {
        public string name { get; set; }
        public string state { get; set; }
        public string digest { get; set; }
        public long size { get; set; }
    }

    private sealed class InstallMetadata
    {
        public string status { get; set; }
        public string installRoot { get; set; }
        public string patchedAsarSha256 { get; set; }
        public string originalAsarSha256 { get; set; }
        public InstalledRelease launcherRelease { get; set; }
    }

    private sealed class InstalledRelease
    {
        public string tag { get; set; }
        public string digest { get; set; }
        public long size { get; set; }
    }
}
