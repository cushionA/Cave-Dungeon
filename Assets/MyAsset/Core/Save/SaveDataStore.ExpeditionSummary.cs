using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Newtonsoft.Json;

namespace Game.Core
{
    public partial class SaveDataStore
    {
        private const string k_IndexStart = "{\"summaryHash\":\"";
        private const string k_IndexField = "\",\"expeditionSummary\":";
        private const int k_HashDigits = 16;
        private const int k_IndexReadSize = 8192;
        private const ulong k_HashSeed = 14695981039346656037UL;
        private const string k_VersionPrefix = "\"version\": ";

        private readonly Dictionary<string, (ulong hash, bool readable, bool newer, ExpeditionSlotSummary summary)> _summaries = new();
        private static readonly int s_MetadataStart = k_IndexStart.Length + k_HashDigits + k_IndexField.Length;

        // メタ情報も本文も同じ .tmp → 本体 → .bak の置換で動く。旧リーダーはこの2フィールドを無視する。
        private static string AttachExpeditionSummary(SaveSlotData slot, string json)
        {
            ExpeditionSlotSummary summary = ExpeditionLaunch.Describe(slot);
            if (summary.Status != ExpeditionSlotStatus.Ready) { return json; }

            string metadata = JsonConvert.SerializeObject(summary, Formatting.None) + ",";
            if (metadata.Length + k_IndexStart.Length + k_IndexField.Length + k_HashDigits + 2 >= k_IndexReadSize) { return json; }
            ulong hash = Fingerprint(Fingerprint(k_HashSeed, metadata.AsSpan()), json.AsSpan(1));
            string header = k_IndexStart + hash.ToString("X16", CultureInfo.InvariantCulture) + k_IndexField + metadata;
            return header + json.Substring(1);
        }

        internal ExpeditionSlotSummary ReadExpeditionSummary(int slot, CancellationToken cancellationToken = default)
        {
            string main = GetSlotFilePath(slot);
            string backup = GetBackupFilePath(slot);
            if (!File.Exists(main) && !File.Exists(backup)) { return new ExpeditionSlotSummary(ExpeditionSlotStatus.Empty); }
            // 本体が新しい版なら、ロードと同じく古い版の .bak には切り替えない。
            string source = main;
            if (!TryReadSummaryFile(main, cancellationToken, out ExpeditionSlotSummary summary, out bool mainIsNewer, out ulong hash))
            {
                if (mainIsNewer || !TryReadSummaryFile(backup, cancellationToken, out summary, out _, out hash))
                    return new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable);
                source = backup;
            }
            if (summary.Status != ExpeditionSlotStatus.Ready) return summary;
            if (summary.SlotIndex != slot) return new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable);
            return new ExpeditionSlotSummary(summary, ReadScreenshot(source, hash));
        }

        // 選択したファイルの完全復元結果を、実際に読んだ内容にだけ適用する。
        private void RecordFullSummary(string path, string text, SaveSlotData saved, bool newer)
        {
            if (!TryReadIndexHash(text.AsSpan(), out ulong expected)) { return; }
            bool readable = saved != null;
            ExpeditionSlotSummary summary = ExpeditionLaunch.Describe(saved);
            lock (_summaries)
            {
                if (_summaries.TryGetValue(path, out var cached) && cached.hash == expected && cached.readable == readable
                    && cached.newer == newer
                    && cached.summary.Equals(summary)) { return; }
            }
            ulong hash = Fingerprint(k_HashSeed, text.AsSpan(s_MetadataStart));
            lock (_summaries) { _summaries[path] = (hash, readable, newer, summary); }
        }

        private bool TryReadSummaryFile(string path, CancellationToken cancellationToken, out ExpeditionSlotSummary summary,
            out bool newer, out ulong hash)
        {
            hash = 0;
            summary = default;
            newer = false;
            if (!File.Exists(path)) { return false; }
            char[] buffer = null;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var reader = new StreamReader(stream);
                buffer = ArrayPool<char>.Shared.Rent(k_IndexReadSize);
                int count = reader.ReadBlock(buffer, 0, k_IndexReadSize);
                ReadOnlySpan<char> first = buffer.AsSpan(0, count);
                bool indexed = TryReadIndexHash(first, out ulong expected);

                // mtime/長さを維持した外部書き換えでも、古い要約を使わない。
                hash = Fingerprint(k_HashSeed, indexed ? first.Slice(s_MetadataStart) : first);
                string metadata = null;
                if (indexed)
                {
                    int lineEnd = first.IndexOf('\n');
                    int comma = lineEnd > 0 && first[lineEnd - 1] == '\r' ? lineEnd - 2 : lineEnd - 1;
                    // 本文の版が現在の版でなければ、要約を使わずロードと同じ検証（移行・新しい版の拒否）に回す。
                    if (comma > s_MetadataStart && first[comma] == ','
                        && TryReadBodyVersion(first.Slice(lineEnd + 1), out int bodyVersion)
                        && SaveFileMigrator.NormalizeVersion(bodyVersion) == _migrator.CurrentVersion)
                    {
                        metadata = new string(buffer, s_MetadataStart, comma - s_MetadataStart);
                    }
                }
                while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hash = Fingerprint(hash, buffer.AsSpan(0, count));
                }
                lock (_summaries)
                {
                    if (_summaries.TryGetValue(path, out var cached) && hash == cached.hash)
                    {
                        summary = cached.summary;
                        newer = cached.newer;
                        return cached.readable;
                    }
                }

                bool readable = indexed && hash == expected && TryDecodeSummary(metadata, out summary);
                if (!readable)
                {
                    // 旧形式・手編集・要約破損時は、ロードと同じ検証を同じファイルハンドルで一度だけ行う。
                    cancellationToken.ThrowIfCancellationRequested();
                    stream.Position = 0;
                    using var legacyReader = new StreamReader(stream);
                    SaveSlotData saved = DeserializeSlotText(legacyReader.ReadToEnd(), out _, out newer);
                    readable = saved != null;
                    summary = ExpeditionLaunch.Describe(saved);
                }
                cancellationToken.ThrowIfCancellationRequested();
                lock (_summaries)
                {
                    // 読取中に完全検証が同じファイルを拒否した場合、その判定を優先する。
                    if (_summaries.TryGetValue(path, out var latest) && latest.hash == hash)
                    {
                        summary = latest.summary;
                        newer = latest.newer;
                        return latest.readable;
                    }
                    _summaries[path] = (hash, readable, newer, summary);
                    return readable;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            finally { if (buffer != null) { ArrayPool<char>.Shared.Return(buffer); } }
        }

        private static bool TryReadIndexHash(ReadOnlySpan<char> source, out ulong hash)
        {
            hash = 0;
            return source.Length > s_MetadataStart && source.StartsWith(k_IndexStart.AsSpan(), StringComparison.Ordinal)
                && source.Slice(k_IndexStart.Length + k_HashDigits).StartsWith(k_IndexField.AsSpan(), StringComparison.Ordinal)
                && ulong.TryParse(source.Slice(k_IndexStart.Length, k_HashDigits), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out hash);
        }

        // 要約の次の行に書かれる本文先頭の `"version": N,` を読む。形が違えば false（完全な検証に回る）。
        private static bool TryReadBodyVersion(ReadOnlySpan<char> body, out int version)
        {
            version = 0;
            int lineEnd = body.IndexOf('\n');
            if (lineEnd < 0) { return false; }
            ReadOnlySpan<char> line = body.Slice(0, lineEnd).Trim();
            ReadOnlySpan<char> prefix = k_VersionPrefix.AsSpan();
            if (!line.StartsWith(prefix, StringComparison.Ordinal) || line.Length < prefix.Length + 2 || line[line.Length - 1] != ',')
            {
                return false;
            }
            return int.TryParse(line.Slice(prefix.Length, line.Length - prefix.Length - 1), NumberStyles.None,
                CultureInfo.InvariantCulture, out version);
        }

        private static bool TryDecodeSummary(string metadata, out ExpeditionSlotSummary summary)
        {
            summary = default;
            if (metadata == null) { return false; }
            try { summary = JsonConvert.DeserializeObject<ExpeditionSlotSummary>(metadata); }
            catch (JsonException) { return false; }
            return summary.Status == ExpeditionSlotStatus.Ready && summary.CycleNumber > 0
                && !string.IsNullOrWhiteSpace(summary.ScenePath);
        }

        private static ulong Fingerprint(ulong hash, ReadOnlySpan<char> text)
        {
            unchecked
            {
                for (int i = 0; i < text.Length; i++) { hash = (hash ^ text[i]) * 1099511628211UL; }
                return hash;
            }
        }
    }
}
