using System;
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

        private readonly Dictionary<string, (ulong hash, bool readable, ExpeditionSlotSummary summary)> _summaries = new();
        private char[] _summaryBuffer;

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
            lock (_summaries)
            {
                string main = GetSlotFilePath(slot);
                string backup = GetBackupFilePath(slot);
                if (!File.Exists(main) && !File.Exists(backup)) { return new ExpeditionSlotSummary(ExpeditionSlotStatus.Empty); }
                if (TryReadSummaryFile(main, cancellationToken, out ExpeditionSlotSummary summary)
                    || TryReadSummaryFile(backup, cancellationToken, out summary))
                {
                    return summary.Status == ExpeditionSlotStatus.Ready && summary.SlotIndex != slot
                        ? new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable) : summary;
                }
                return new ExpeditionSlotSummary(ExpeditionSlotStatus.Unavailable);
            }
        }

        private bool TryReadSummaryFile(string path, CancellationToken cancellationToken, out ExpeditionSlotSummary summary)
        {
            summary = default;
            if (!File.Exists(path)) { return false; }
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var reader = new StreamReader(stream);
                char[] buffer = _summaryBuffer ??= new char[k_IndexReadSize];
                int count = reader.ReadBlock(buffer, 0, buffer.Length);
                ReadOnlySpan<char> first = buffer.AsSpan(0, count);
                int start = k_IndexStart.Length + k_HashDigits + k_IndexField.Length;
                ulong expected = 0;
                bool indexed = count > start && first.StartsWith(k_IndexStart.AsSpan(), StringComparison.Ordinal)
                    && first.Slice(k_IndexStart.Length + k_HashDigits).StartsWith(k_IndexField.AsSpan(), StringComparison.Ordinal)
                    && ulong.TryParse(first.Slice(k_IndexStart.Length, k_HashDigits), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out expected);

                // mtime/長さを維持した外部書き換えでも、古い要約を使わない。文字列・本文DTOは生成しない。
                ulong hash = Fingerprint(k_HashSeed, indexed ? first.Slice(start) : first);
                string metadata = null;
                if (indexed && (!_summaries.TryGetValue(path, out var previous) || previous.hash != expected))
                {
                    int lineEnd = first.IndexOf('\n');
                    int comma = lineEnd > 0 && first[lineEnd - 1] == '\r' ? lineEnd - 2 : lineEnd - 1;
                    if (comma > start && first[comma] == ',') { metadata = new string(buffer, start, comma - start); }
                }
                while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hash = Fingerprint(hash, buffer.AsSpan(0, count));
                }
                if (_summaries.TryGetValue(path, out var cached) && hash == cached.hash)
                {
                    summary = cached.summary;
                    return cached.readable;
                }

                bool readable = indexed && hash == expected && TryDecodeSummary(metadata, out summary);
                if (!readable)
                {
                    // 旧形式・手編集・要約破損時は、ロードと同じ検証を同じファイルハンドルで一度だけ行う。
                    cancellationToken.ThrowIfCancellationRequested();
                    stream.Position = 0;
                    using var legacyReader = new StreamReader(stream);
                    SaveSlotData saved = DeserializeSlotText(legacyReader.ReadToEnd(), out _);
                    readable = saved != null;
                    summary = ExpeditionLaunch.Describe(saved);
                }
                _summaries[path] = (hash, readable, summary);
                return readable;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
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
