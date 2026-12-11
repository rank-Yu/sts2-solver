// Relic migration provenance adapted from sparkbarry/sts2-solver tests/Golden/ManifestBuilder.cs
// at ee429581fd7ee914bccc5b0c918d5ce8c2e6de4b (MIT; Copyright (c) 2026 rank-Yu; contribution by sparkbarry).
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sts2Solver.Simulation.Combat;

namespace Sts2Solver.Golden;

internal static class ManifestProvenance
{
    internal const string D1 = "75217006903195bc94654680423bb9ca580ec48a";
    internal const string D2 = "75217006903195bc94654680423bb9ca580ec48a";
    internal const string D1Config = "66a43838d89e7a03b05c0f04d5e4941ff555baec";
    internal const string FormatMigration =
        "游戏 0.113.0 Beta (16ac0fe3)：Rules/Battle 格式 5→7，外部关键词、三字节费用修正、愚者和模式状态。"
        + "D1 全部从新版原引擎重捕获并按旧游走种子重录；两条失效前缀改为固定输入，两个新增准备选项复用首根种子，"
        + "新增愚者、恐惧、极速和关键词用例。D2 重新捕获当前生产协调器请求，前缀及准备根另加固定预算搜索，"
        + "按当前求解器生成期望结果。原提交哈希保留为语料祖先；具体变更原因及内容哈希见 d1Rerecord/refreeze。"
        + "格式 9 使用当前 64 字节卡牌与 43856 字节 Battle，固定遗物清单独立编码；RULE 删除派生笔尖下标，"
        + "SREQ 12 删除失效基线并固定选项顺序。迁移用清理前内核回放核对旧状态哈希，仅改卡牌哈希以转换评分表示；"
        + "全部录制动作、下界、路线特征与 SRES 6 期望保持不变。"
        + "格式 10 新增拇指夹，按遗物身份迁移共享清单、变量表和下界表中的编号；"
        + "Battle 打包前缀、全部状态与特征哈希、动作和 SRES 6 期望逐字节不变。"
        + "格式 11 同时新增讲述者（STORYTELLER）和黑曜石钳子（OBSIDIAN_VICE），"
        + "按遗物身份统一迁移共享清单、变量表、UnsettlingLampRelicId 和下界表中的编号；"
        + "Battle 打包前缀、全部状态与特征哈希、动作和 SRES 6 期望逐字节不变，"
        + "SRES 只随请求哈希改名。"
        + "格式 12 补齐 0.113.0/0.113.1 事件卡牌、能力和遗物，按原生内容名迁移所有编号引用。"
        + "Wuppy 复用头部 16 字节填充，Battle 总大小不变；404 个原场景按旧种子重录，新增 9 个原生场景。"
        + "原场景根状态经 0.113.1 原生导入逐一核对；2094 份搜索期望重算后路线和统计逐字节不变。"
        + "D1 文件 404→413、根 414→423、K1 5070→5110、游走 14928→15072、状态 473898→477092、转换 461415→464465。"
        + "格式 13 将每卡费用修饰容量由 10 缩为 4：Card 64→46 字节，Battle 43856→32264 字节，头部 2896→2824 字节。"
        + "按字段迁移全部根与选牌载荷，保留输入、规则数值和动作；旧槽尾部必须为空。"
        + "D1 按原游走种子重录状态及卡牌指纹，D2 保留原搜索预算重算期望，具体验证与计数见 d1Rerecord/refreeze。"
        + "格式 14 将能力容量由 28 提高到 32，Battle 32264→32360、头部2824→2920字节。"
        + "全部根按字段迁移，仅补入空能力槽；运行时和搜索存储均保留连续的定长能力数组。"
        + "格式 15 将药水槽由 5 提高到 12，Battle 32360→32376、头部2920→2936字节；新增槽清零，保留原动作和搜索预算。"
        + "格式 16 删除 Rules.RootLostHpMask；额外回合按原生玩家回合编号清空失血标记。变牌区分各角色原生卡池，规则表由当前原版重新捕获；Battle 布局、录制动作和搜索预算不变。"
        + "格式 17 按游戏 0.114.0 Beta（a7b9a9c0）重新捕获卡牌、能力及其编号和战斗初态，按历史种子重录随机路线。"
        + "用药门槛（格式不变）：RULE 对象、D1 配置和 SREQ 的药水战略成本表按 18→12、14→10、9→8 迁移（0 不变），RULE 随内容哈希改名；SREQ 胜利目标按迁移后的请求重算，迁移前先用旧内核逐个复现原冻结值；可喝两瓶及以上或会生成药水的请求去掉按旧半价算出的现任种子。D1 全部按当前内核重录，D2 全部重冻。"
        + "格式 20 按测试版 0.115.0（5b7e59a8）重新捕获规则、旋律历史、回血上限和战斗初态，并按历史种子重录模拟和搜索。";
    /// <summary>
    /// Set only by the refreeze command for the manifest it writes: a content hash of the newly
    /// generated D2 expected results. The original capture hashes stay in <see cref="D1"/> and
    /// <see cref="D2"/>; this field records the new result provenance without changing the strict
    /// verifier's expected constants for the frozen data directory.
    /// </summary>
    internal static string? Refreeze { get; set; }

    /// <summary>
    /// Set only by the rerecord command for the manifest it writes: the re-recorded root names, the
    /// reason and a content hash of the new <c>golden.br</c> bytes. Like <see cref="Refreeze"/> it is
    /// carried through ordinary manifest rewrites instead of being dropped.
    /// </summary>
    internal static string? D1Rerecord { get; set; }
}

internal static class ManifestBuilder
{
    private const long TargetBytes = 52_428_800;
    private static readonly Regex AllowedFile = new(
        @"^(?:objects/rules/[0-9a-f]{64}\.br"
        + @"|d1/[^/]+/(?:config\.br|golden\.br|meta\.json)"
        + @"|d2/requests/[0-9a-f]{64}\.request\.br"
        + @"|d2/expected/[0-9a-f]{64}\.result\.br"
        + @"|d2/replay-report-[0-9]+-of-[0-9]+\.json"
        + @"|d2/rules-index-[0-9]+-of-[0-9]+\.json)$",
        RegexOptions.CultureInvariant);

    internal static void Write(string dataDirectory)
    {
        string rootDirectory = Path.GetFullPath(dataDirectory);
        if (!Directory.Exists(rootDirectory))
            throw new InvalidDataException($"数据目录不存在：{dataDirectory}");

        List<FileEntry> entries = [];
        foreach (string path in Directory.EnumerateFiles(rootDirectory, "*", SearchOption.AllDirectories))
        {
            string relative = RelativePath(rootDirectory, path);
            if (relative == "manifest.json")
                continue;
            if (!AllowedFile.IsMatch(relative))
                throw new InvalidDataException($"manifest 不认识的文件：{relative}");
            byte[] bytes = File.ReadAllBytes(path);
            entries.Add(new FileEntry(relative, bytes.Length,
                Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()));
        }
        entries.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));

        string d1Directory = Path.Combine(rootDirectory, "d1");
        string objectsDirectory = Path.Combine(rootDirectory, "objects", "rules");
        string d2Directory = Path.Combine(rootDirectory, "d2");
        string requestDirectory = Path.Combine(d2Directory, "requests");
        string expectedDirectory = Path.Combine(d2Directory, "expected");
        if (!Directory.Exists(d1Directory) || !Directory.Exists(objectsDirectory)
            || !Directory.Exists(requestDirectory) || !Directory.Exists(expectedDirectory))
            throw new InvalidDataException("manifest 布局缺少 d1/objects/d2 必需的目录。");

        HashSet<string> referencedRules = new(StringComparer.Ordinal);
        int d1Roots = 0, d1K1 = 0, d1Walks = 0, d1WalkStates = 0, d1Transitions = 0;
        string[] d1Directories = Directory.EnumerateDirectories(d1Directory)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        foreach (string directory in d1Directories)
        {
            string rootName = Path.GetFileName(directory);
            if (Directory.EnumerateDirectories(directory).Any())
                throw new InvalidDataException($"D1 根 {rootName} 含有未知子目录。");
            HashSet<string> names = Directory.EnumerateFiles(directory)
                .Select(Path.GetFileName)
                .ToHashSet(StringComparer.Ordinal)!;
            if (!names.SetEquals(new[] { "config.br", "golden.br", "meta.json" }))
                throw new InvalidDataException($"D1 根 {rootName} 必须恰好有 config.br、golden.br、meta.json。");

            string metaPath = Path.Combine(directory, "meta.json");
            using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(metaPath));
            JsonElement metaRoot = meta.RootElement;
            if (metaRoot.GetProperty("formatVersion").GetInt32() != Codec.FormatVersion
                || metaRoot.GetProperty("battleSize").GetInt32() != BattleCodec.SerializedSize)
                throw new InvalidDataException($"D1 根 {rootName} 的格式版本或战斗大小不符。");
            string rulesHash = metaRoot.GetProperty("rulesSha256").GetString()
                ?? throw new InvalidDataException($"D1 根 {rootName} 缺少 rulesSha256。");
            if (!IsHash(rulesHash))
                throw new InvalidDataException($"D1 根 {rootName} 的 rulesSha256 非法。");
            referencedRules.Add(rulesHash);
            JsonElement counts = metaRoot.GetProperty("counts");
            d1Roots += NonNegative(counts, "roots", rootName);
            d1K1 += NonNegative(counts, "k1", rootName);
            d1Walks += NonNegative(counts, "walks", rootName);
            d1WalkStates += NonNegative(counts, "walkStates", rootName);
            d1Transitions += NonNegative(counts, "transitions", rootName);
        }

        HashSet<string> requestHashes = HashesIn(requestDirectory, "*.request.br", ".request.br");
        HashSet<string> expectedHashes = HashesIn(expectedDirectory, "*.result.br", ".result.br");
        if (!requestHashes.SetEquals(expectedHashes))
            throw new InvalidDataException("D2 requests 与 expected 文件不一一对应。");

        int captured = -1, unique = -1, comparable = 0, equal = 0, mismatch = 0, timeAffected = 0;
        int reportCount = 0;
        foreach (string reportPath in Directory.EnumerateFiles(d2Directory, "replay-report-*.json")
                     .OrderBy(static path => path, StringComparer.Ordinal))
        {
            using JsonDocument report = JsonDocument.Parse(File.ReadAllText(reportPath));
            JsonElement reportRoot = report.RootElement;
            if (reportRoot.GetProperty("formatVersion").GetInt32() != Codec.FormatVersion)
                throw new InvalidDataException($"{Path.GetFileName(reportPath)} 的格式版本不符。");
            int reportCaptured = reportRoot.GetProperty("requestsCaptured").GetInt32();
            int reportUnique = reportRoot.GetProperty("requestsUnique").GetInt32();
            if (captured < 0)
            {
                captured = reportCaptured;
                unique = reportUnique;
            }
            else if (captured != reportCaptured || unique != reportUnique)
            {
                throw new InvalidDataException("D2 replay-report 的 captured/unique 计数不一致。");
            }
            comparable += reportRoot.GetProperty("comparable").GetInt32();
            equal += reportRoot.GetProperty("equal").GetInt32();
            mismatch += reportRoot.GetProperty("mismatch").GetInt32();
            timeAffected += reportRoot.GetProperty("timeAffected").GetInt32();
            reportCount++;
        }
        if (reportCount == 0)
            throw new InvalidDataException("缺少 D2 replay-report-*.json。");
        if (unique != requestHashes.Count)
            throw new InvalidDataException("D2 replay-report 的 unique 计数与请求文件数不符。");

        Dictionary<string, string> rulesIndex = new(StringComparer.Ordinal);
        int indexCount = 0;
        foreach (string indexPath in Directory.EnumerateFiles(d2Directory, "rules-index-*.json")
                     .OrderBy(static path => path, StringComparer.Ordinal))
        {
            using JsonDocument index = JsonDocument.Parse(File.ReadAllText(indexPath));
            foreach (JsonProperty property in index.RootElement.EnumerateObject())
            {
                string requestHash = property.Name;
                string rulesHash = property.Value.GetString()
                    ?? throw new InvalidDataException($"{Path.GetFileName(indexPath)} 的规则引用不是字符串。");
                if (!IsHash(requestHash) || !IsHash(rulesHash))
                    throw new InvalidDataException($"{Path.GetFileName(indexPath)} 含有非法哈希。");
                if (rulesIndex.TryGetValue(requestHash, out string? existing)
                    && !string.Equals(existing, rulesHash, StringComparison.Ordinal))
                    throw new InvalidDataException($"D2 请求 {requestHash} 的规则引用不一致。");
                rulesIndex[requestHash] = rulesHash;
            }
            indexCount++;
        }
        if (requestHashes.Count > 0 && indexCount == 0)
            throw new InvalidDataException("缺少 D2 rules-index-*.json。");
        if (!rulesIndex.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(requestHashes))
            throw new InvalidDataException("D2 规则索引没有覆盖全部请求或含未知请求。");

        HashSet<string> ruleObjects = entries
            .Where(static entry => entry.Path.StartsWith("objects/rules/", StringComparison.Ordinal))
            .Select(static entry => entry.Path["objects/rules/".Length..^".br".Length])
            .ToHashSet(StringComparer.Ordinal);
        // SREQ embeds its complete RULE bytes: D2 rules-index values do not reference
        // objects/rules entries. Only D1 meta.rulesSha256 does.
        string[] orphanRules = ruleObjects.Where(hash => !referencedRules.Contains(hash))
            .Order(StringComparer.Ordinal).ToArray();
        if (orphanRules.Length > 0)
            throw new InvalidDataException($"manifest 不认识的孤儿规则对象：{string.Join(",", orphanRules)}");
        string[] missingRules = referencedRules.Where(hash => !ruleObjects.Contains(hash))
            .Order(StringComparer.Ordinal).ToArray();
        if (missingRules.Length > 0)
            throw new InvalidDataException($"manifest 缺少 D1 引用的规则对象：{string.Join(",", missingRules)}");

        long totalBytes = entries.Sum(static entry => entry.Bytes);
        (string? existingRefreeze, string? existingRerecord) = ReadProvenance(
            Path.Combine(rootDirectory, "manifest.json"));
        byte[] manifestBytes = WriteJson(d1Directories.Length, d1Roots, d1K1, d1Walks, d1WalkStates,
            d1Transitions, captured, unique, expectedHashes.Count, comparable, equal, mismatch,
            timeAffected, totalBytes, entries, existingRefreeze, existingRerecord);
        string manifestPath = Path.Combine(rootDirectory, "manifest.json");
        string temporary = manifestPath + ".tmp";
        File.WriteAllBytes(temporary, manifestBytes);
        File.Move(temporary, manifestPath, overwrite: true);
        Console.WriteLine($"MANIFEST_WRITTEN files={entries.Count} totalBytes={totalBytes} "
            + $"d1Files={d1Directories.Length} d1Roots={d1Roots} d1K1={d1K1} d1Walks={d1Walks} "
            + $"d1WalkStates={d1WalkStates} d1Transitions={d1Transitions} d1Configs={d1Directories.Length} "
            + $"d2Requests={requestHashes.Count} d2Expected={expectedHashes.Count}");
    }

    private static (string? Refreeze, string? D1Rerecord) ReadProvenance(string manifestPath)
    {
        if (!File.Exists(manifestPath))
            return (null, null);
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        if (!manifest.RootElement.TryGetProperty("provenance", out JsonElement provenance))
            return (null, null);
        return (
            provenance.TryGetProperty("refreeze", out JsonElement refreeze)
                ? refreeze.GetString()
                : null,
            provenance.TryGetProperty("d1Rerecord", out JsonElement rerecord)
                ? rerecord.GetString()
                : null);
    }

    private static byte[] WriteJson(int d1Files, int d1Roots, int d1K1, int d1Walks,
        int d1WalkStates, int d1Transitions, int captured, int unique, int expected, int comparable,
        int equal, int mismatch, int timeAffected, long totalBytes, List<FileEntry> entries,
        string? existingRefreeze, string? existingRerecord)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", Codec.FormatVersion);
            writer.WriteNumber("battleSize", BattleCodec.SerializedSize);
            writer.WriteStartObject("provenance");
            writer.WriteString("d1", ManifestProvenance.D1);
            writer.WriteString("d2", ManifestProvenance.D2);
            writer.WriteString("d1Config", ManifestProvenance.D1Config);
            writer.WriteString("formatMigration", ManifestProvenance.FormatMigration);
            string? refreeze = ManifestProvenance.Refreeze ?? existingRefreeze;
            if (refreeze != null)
                writer.WriteString("refreeze", refreeze);
            string? rerecord = ManifestProvenance.D1Rerecord ?? existingRerecord;
            if (rerecord != null)
                writer.WriteString("d1Rerecord", rerecord);
            writer.WriteEndObject();
            writer.WriteString("compression", "brotli");
            writer.WriteStartObject("counts");
            writer.WriteStartObject("d1");
            writer.WriteNumber("roots", d1Roots);
            writer.WriteNumber("k1", d1K1);
            writer.WriteNumber("walks", d1Walks);
            writer.WriteNumber("walkStates", d1WalkStates);
            writer.WriteNumber("transitions", d1Transitions);
            writer.WriteNumber("files", d1Files);
            writer.WriteEndObject();
            writer.WriteStartObject("d2");
            writer.WriteNumber("capturedCalls", captured);
            writer.WriteNumber("uniqueRequests", unique);
            writer.WriteNumber("expectedResults", expected);
            writer.WriteNumber("comparable", comparable);
            writer.WriteNumber("equal", equal);
            writer.WriteNumber("mismatch", mismatch);
            writer.WriteNumber("timeAffected", timeAffected);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteNumber("totalBytes", totalBytes);
            writer.WriteNumber("targetBytes", TargetBytes);
            writer.WriteStartArray("files");
            foreach (FileEntry entry in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("path", entry.Path);
                writer.WriteNumber("bytes", entry.Bytes);
                writer.WriteString("sha256", entry.Sha256);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        byte[] json = stream.ToArray();
        byte[] withNewline = new byte[json.Length + 1];
        json.CopyTo(withNewline, 0);
        withNewline[^1] = (byte)'\n';
        return withNewline;
    }

    private static HashSet<string> HashesIn(string directory, string pattern, string suffix)
    {
        HashSet<string> hashes = new(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(directory, pattern))
        {
            string name = Path.GetFileName(path);
            string hash = name[..^suffix.Length];
            if (!IsHash(hash))
                throw new InvalidDataException($"D2 文件名不是 SHA-256：{name}");
            if (!hashes.Add(hash))
                throw new InvalidDataException($"D2 哈希重复：{hash}");
        }
        return hashes;
    }

    private static int NonNegative(JsonElement counts, string name, string rootName)
    {
        int value = counts.GetProperty(name).GetInt32();
        if (value < 0)
            throw new InvalidDataException($"D1 根 {rootName} 的 {name} 为负数。");
        return value;
    }

    private static bool IsHash(string text)
        => text.Length == 64 && text.All(static character => character is >= '0' and <= '9'
            or >= 'a' and <= 'f');

    private static string RelativePath(string rootDirectory, string path)
        => Path.GetRelativePath(rootDirectory, path).Replace(Path.DirectorySeparatorChar, '/');

    private sealed record FileEntry(string Path, long Bytes, string Sha256);
}

internal static class ManifestCommand
{
    internal static int Run(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("用法：Golden manifest <data-dir>");
            return 2;
        }
        ManifestBuilder.Write(args[0]);
        return 0;
    }
}
