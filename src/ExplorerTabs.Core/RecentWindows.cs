using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace ExplorerTabs.Core
{
    /// <summary>One window directory that was successfully opened by the host, newest first.</summary>
    [DataContract]
    public sealed class RecentWindowEntry
    {
        [DataMember] public string Directory { get; set; } = "";
        [DataMember(EmitDefaultValue = false)] public string? Alias { get; set; }
        [DataMember] public long OpenedUtcTicks { get; set; }
        public RecentWindowEntry Copy() => new RecentWindowEntry { Directory = Directory, Alias = Alias, OpenedUtcTicks = OpenedUtcTicks };
        public DateTime OpenedUtc => new DateTime(OpenedUtcTicks, DateTimeKind.Utc);
    }

    /// <summary>Bounded most-recently-opened window history, stored separately from the
    /// session snapshot so one unreadable tab can never block recording other windows.</summary>
    [DataContract]
    public sealed class RecentWindowHistory
    {
        public const int MaxEntries = 100;
        [DataMember] public int Version { get; set; } = 1;
        [DataMember] public List<RecentWindowEntry> Entries { get; set; } = new List<RecentWindowEntry>();
        public RecentWindowHistory Copy() => new RecentWindowHistory
        {
            Version = Version, Entries = Entries.Select(e => e.Copy()).ToList()
        };

        public static void Validate(RecentWindowHistory history)
        {
            if (history == null || history.Version != 1 || history.Entries == null || history.Entries.Count > MaxEntries)
                throw new InvalidDataException("最近窗口历史版本或容量无效，原文件保留。");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in history.Entries)
            {
                if (entry == null || entry.OpenedUtcTicks <= 0) throw new InvalidDataException("最近窗口历史条目无效。");
                string directory = FolderTarget.Normalize(entry.Directory);
                if (!seen.Add(directory)) throw new InvalidDataException("最近窗口历史含重复窗口目录。");
                if (entry.Alias != null) TabManagementPolicy.NormalizeTitle(entry.Alias);
            }
        }

        /// <summary>Records/updates a successfully opened window directory at the front of the
        /// history (MRU). Returns true when the history actually changed.</summary>
        public static bool Record(RecentWindowHistory history, string directory, string? alias, DateTime utcNow)
        {
            if (history == null) throw new ArgumentNullException(nameof(history));
            directory = FolderTarget.Normalize(directory);
            if (alias != null) alias = TabManagementPolicy.NormalizeTitle(alias);
            int existing = history.Entries.FindIndex(e => FolderTarget.Same(e.Directory, directory));
            string? mergedAlias = alias ?? (existing >= 0 ? history.Entries[existing].Alias : null);
            long ticks = utcNow.ToUniversalTime().Ticks;
            if (existing == 0 && string.Equals(history.Entries[0].Alias, mergedAlias, StringComparison.Ordinal))
            {
                history.Entries[0].Directory = directory;
                history.Entries[0].OpenedUtcTicks = ticks;
                return true;
            }
            if (existing >= 0) history.Entries.RemoveAt(existing);
            history.Entries.Insert(0, new RecentWindowEntry { Directory = directory, Alias = mergedAlias, OpenedUtcTicks = ticks });
            if (history.Entries.Count > MaxEntries) history.Entries.RemoveRange(MaxEntries, history.Entries.Count - MaxEntries);
            return true;
        }
    }

    public interface IRecentWindowStore { RecentWindowHistory? Read(); void Save(RecentWindowHistory history); }

    public sealed class RecentWindowStore : IRecentWindowStore
    {
        public const int MaxBytes = 256 * 1024;
        public string FilePath { get; }
        public RecentWindowStore(string file) { FilePath = Path.GetFullPath(file); }

        public RecentWindowHistory? Read()
        {
            if (!File.Exists(FilePath)) return null;
            if (new FileInfo(FilePath).Length > MaxBytes) throw new InvalidDataException("最近窗口历史超过 256 KB，未读取或覆盖。");
            using (var stream = File.OpenRead(FilePath))
            {
                var result = (RecentWindowHistory?)new DataContractJsonSerializer(typeof(RecentWindowHistory)).ReadObject(stream);
                if (result == null) throw new InvalidDataException("最近窗口历史为空。");
                RecentWindowHistory.Validate(result);
                return result;
            }
        }

        public void Save(RecentWindowHistory history)
        {
            RecentWindowHistory.Validate(history);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(RecentWindowHistory)).WriteObject(stream, history);
                    if (stream.Length > MaxBytes) throw new InvalidDataException("最近窗口历史超过 256 KB，旧文件保留。");
                    stream.Flush(true);
                }
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, null); else File.Move(temp, FilePath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
