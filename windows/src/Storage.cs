using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace JableTop20Tracker
{
    static class Storage
    {
        const string StorageMutexName = @"Local\JableTracker_StorageMutex";
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static DateTime LastWatchlistWriteUtc { get; private set; }

        public static T WithStorageMutex<T>(Func<T> func)
        {
            Mutex mutex = null;
            bool acquired = false;
            try
            {
                mutex = new Mutex(false, StorageMutexName);
                try
                {
                    acquired = mutex.WaitOne(5000);
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }
                return func();
            }
            finally
            {
                if (acquired && mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
                if (mutex != null)
                {
                    try { mutex.Dispose(); } catch { }
                }
            }
        }

        public static void WithStorageMutex(Action action)
        {
            WithStorageMutex<object>(() =>
            {
                action();
                return null;
            });
        }

        public static void AtomicWriteAllText(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sw = new StreamWriter(fs, Utf8NoBom))
                {
                    sw.Write(content ?? "");
                    sw.Flush();
                    fs.Flush(true);
                }

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, null, true);
                        tmp = null;
                    }
                    catch
                    {
                        File.Copy(tmp, path, true);
                    }
                }
                else
                {
                    try
                    {
                        File.Move(tmp, path);
                        tmp = null;
                    }
                    catch
                    {
                        File.Copy(tmp, path, true);
                    }
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(tmp) && File.Exists(tmp))
                {
                    try { File.Delete(tmp); } catch { }
                }
            }
        }

        static void BackupCorruptFile(string path, string reason)
        {
            try
            {
                if (File.Exists(path))
                {
                    string bak = path + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak";
                    File.Copy(path, bak, true);
                    LogWarning(string.Format("检测到配置文件损坏 ({0})，已备份至 {1} 并恢复默认配置。原因：{2}",
                        Path.GetFileName(path), Path.GetFileName(bak), reason));
                }
            }
            catch { }
        }

        public static void LogWarning(string message)
        {
            try
            {
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] [WARN] " + message + Environment.NewLine;
                File.AppendAllText(Program.LogPath, line, Utf8NoBom);
            }
            catch { }
        }

        public static WatchlistData CreateDefaultWatchlist()
        {
            return new WatchlistData
            {
                generatedAt = DateTime.UtcNow.ToString("o"),
                top20 = new List<ActressInfo>
                {
                    new ActressInfo { rank = 1, name = "濑户环奈", jpName = "瀬戸環奈", modelUrl = "-" },
                    new ActressInfo { rank = 2, name = "河北彩花 (河北彩伽)", jpName = "河北彩花", modelUrl = "-" },
                    new ActressInfo { rank = 3, name = "石川澪", jpName = "石川澪", modelUrl = "-" },
                    new ActressInfo { rank = 4, name = "樱空桃", jpName = "桜空もも", modelUrl = "-" },
                    new ActressInfo { rank = 5, name = "凪光", jpName = "凪ひかる", modelUrl = "-" },
                    new ActressInfo { rank = 6, name = "松本一香", jpName = "松本いちか", modelUrl = "-" },
                    new ActressInfo { rank = 7, name = "弥生美月", jpName = "弥生みづき", modelUrl = "-" },
                    new ActressInfo { rank = 8, name = "美园和花", jpName = "美園和花", modelUrl = "-" },
                    new ActressInfo { rank = 9, name = "五日市芽依", jpName = "五日市芽依", modelUrl = "-" },
                    new ActressInfo { rank = 10, name = "明里䌷", jpName = "明里つむぎ", modelUrl = "-" },
                    new ActressInfo { rank = 11, name = "伊藤舞雪", jpName = "伊藤舞雪", modelUrl = "-" },
                    new ActressInfo { rank = 12, name = "枫富爱", jpName = "楓ふうあ", modelUrl = "-" },
                    new ActressInfo { rank = 13, name = "小宵虎南", jpName = "小宵こなん", modelUrl = "-" },
                    new ActressInfo { rank = 14, name = "凉森玲梦", jpName = "涼森れむ", modelUrl = "-" },
                    new ActressInfo { rank = 15, name = "八木奈奈", jpName = "八木奈々", modelUrl = "-" },
                    new ActressInfo { rank = 16, name = "七森莉莉", jpName = "七ツ森りり", modelUrl = "-" },
                    new ActressInfo { rank = 17, name = "宫下玲奈", jpName = "宮下玲奈", modelUrl = "-" },
                    new ActressInfo { rank = 18, name = "未步奈奈", jpName = "未歩なな", modelUrl = "-" },
                    new ActressInfo { rank = 19, name = "田野忧", jpName = "田野憂", modelUrl = "-" },
                    new ActressInfo { rank = 20, name = "金松季步", jpName = "金松季歩", modelUrl = "-" }
                },
                seenVideoCodes = new List<string>(),
                favoriteCodes = new List<string>()
            };
        }

        public static void EnsureDefaultFiles()
        {
            WithStorageMutex(() =>
            {
                if (!File.Exists(Program.WatchlistPath))
                {
                    SaveWatchlistInternal(CreateDefaultWatchlist());
                }
                if (!File.Exists(Program.ConfigPath))
                {
                    SaveConfigInternal(new PushConfig());
                }
            });
        }

        public static WatchlistData LoadWatchlist()
        {
            return WithStorageMutex(() =>
            {
                if (!File.Exists(Program.WatchlistPath))
                {
                    var def = CreateDefaultWatchlist();
                    SaveWatchlistInternal(def);
                    return def;
                }

                try
                {
                    var js = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };
                    string json = File.ReadAllText(Program.WatchlistPath, Encoding.UTF8);
                    var data = js.Deserialize<WatchlistData>(json);
                    if (data == null) throw new InvalidDataException("Watchlist JSON deserialized to null.");
                    SanitizeWatchlist(data);
                    try { LastWatchlistWriteUtc = File.GetLastWriteTimeUtc(Program.WatchlistPath); } catch { }
                    return data;
                }
                catch (Exception ex)
                {
                    BackupCorruptFile(Program.WatchlistPath, ex.Message);
                    var def = CreateDefaultWatchlist();
                    SaveWatchlistInternal(def);
                    return def;
                }
            });
        }

        public static bool HasExternalWatchlistChange()
        {
            try
            {
                if (!File.Exists(Program.WatchlistPath)) return false;
                DateTime currentUtc = File.GetLastWriteTimeUtc(Program.WatchlistPath);
                return LastWatchlistWriteUtc > DateTime.MinValue && currentUtc > LastWatchlistWriteUtc.AddSeconds(1);
            }
            catch
            {
                return false;
            }
        }

        public static void SaveWatchlist(WatchlistData data)
        {
            WithStorageMutex(() => SaveWatchlistInternal(data));
        }

        static void SanitizeWatchlist(WatchlistData data)
        {
            if (data.top20 == null) data.top20 = new List<ActressInfo>();
            if (data.seenVideoCodes == null) data.seenVideoCodes = new List<string>();
            if (data.favoriteCodes == null) data.favoriteCodes = new List<string>();
        }

        static void SaveWatchlistInternal(WatchlistData data)
        {
            if (data == null) data = CreateDefaultWatchlist();
            SanitizeWatchlist(data);

            var js = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };
            Dictionary<string, object> raw = null;
            if (File.Exists(Program.WatchlistPath))
            {
                try { raw = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Program.WatchlistPath, Encoding.UTF8)); }
                catch { raw = null; }
            }
            if (raw == null) raw = new Dictionary<string, object>();
            raw["generatedAt"] = string.IsNullOrWhiteSpace(data.generatedAt) ? DateTime.UtcNow.ToString("o") : data.generatedAt;

            var listToSave = new List<ActressInfo>();
            for (int i = 0; i < data.top20.Count; i++)
            {
                var a = data.top20[i];
                if (a == null) continue;
                string nm = (a.name ?? "").Trim();
                string jp = string.IsNullOrWhiteSpace(a.jpName) ? nm : a.jpName.Trim();
                if (string.IsNullOrEmpty(nm) && string.IsNullOrEmpty(jp)) continue;
                listToSave.Add(new ActressInfo
                {
                    rank = listToSave.Count + 1,
                    name = string.IsNullOrEmpty(nm) ? jp : nm,
                    jpName = jp,
                    modelUrl = string.IsNullOrWhiteSpace(a.modelUrl) ? "-" : a.modelUrl.Trim()
                });
            }

            data.top20 = listToSave;
            data.seenVideoCodes = NormalizeCodeList(data.seenVideoCodes);
            data.favoriteCodes = NormalizeCodeList(data.favoriteCodes);

            raw["top20"] = data.top20;
            raw["seenVideoCodes"] = data.seenVideoCodes;
            raw["favoriteCodes"] = data.favoriteCodes;

            AtomicWriteAllText(Program.WatchlistPath, FormatJson(js.Serialize(raw)));
            try { LastWatchlistWriteUtc = File.GetLastWriteTimeUtc(Program.WatchlistPath); } catch { }
        }

        static List<string> NormalizeCodeList(List<string> codes)
        {
            if (codes == null) return new List<string>();
            return codes
                .Select(c => (c ?? "").Trim().ToUpperInvariant())
                .Where(c => c.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.Ordinal)
                .ToList();
        }

        public static PushConfig LoadConfig()
        {
            return WithStorageMutex(() =>
            {
                if (!File.Exists(Program.ConfigPath))
                {
                    var def = new PushConfig();
                    SaveConfigInternal(def);
                    return def;
                }

                try
                {
                    var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                    string json = File.ReadAllText(Program.ConfigPath, Encoding.UTF8);
                    var cfg = js.Deserialize<PushConfig>(json);
                    if (cfg == null) throw new InvalidDataException("Config JSON deserialized to null.");
                    SanitizeConfig(cfg);
                    return cfg;
                }
                catch (Exception ex)
                {
                    BackupCorruptFile(Program.ConfigPath, ex.Message);
                    var def = new PushConfig();
                    SaveConfigInternal(def);
                    return def;
                }
            });
        }

        static void SanitizeConfig(PushConfig cfg)
        {
            if (cfg.maxPerActress <= 0 || cfg.maxPerActress > 50) cfg.maxPerActress = 8;
            if (string.IsNullOrWhiteSpace(cfg.channel)) cfg.channel = "none";
            if (cfg.tokenOrUrl == null) cfg.tokenOrUrl = "";
            if (string.IsNullOrWhiteSpace(cfg.searchApiProvider)) cfg.searchApiProvider = "auto";
            if (cfg.searchApiKey == null) cfg.searchApiKey = "";
            if (cfg.githubRepo == null) cfg.githubRepo = AppMeta.DefaultGitHubRepo;
            if (cfg.githubToken == null) cfg.githubToken = "";
            if (cfg.browserPath == null) cfg.browserPath = "";
            if (cfg.sortMode != "default" && cfg.sortMode != "date" && cfg.sortMode != "rank" && cfg.sortMode != "sub")
                cfg.sortMode = "default";
            if (cfg.themeMode != "system" && cfg.themeMode != "light" && cfg.themeMode != "dark")
                cfg.themeMode = "system";
        }

        public static void SaveConfig(PushConfig cfg)
        {
            WithStorageMutex(() => SaveConfigInternal(cfg));
        }

        static void SaveConfigInternal(PushConfig cfg)
        {
            if (cfg == null) cfg = new PushConfig();
            SanitizeConfig(cfg);
            var js = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            AtomicWriteAllText(Program.ConfigPath, FormatJson(js.Serialize(cfg)));
        }

        public static void ExportWatchlist(WatchlistData data, string targetPath)
        {
            if (data == null) data = CreateDefaultWatchlist();
            SanitizeWatchlist(data);
            var payload = new Dictionary<string, object>();
            payload["generatedAt"] = DateTime.UtcNow.ToString("o");
            payload["top20"] = data.top20.Select((a, idx) => new ActressInfo
            {
                rank = idx + 1,
                name = (a.name ?? "").Trim(),
                jpName = string.IsNullOrWhiteSpace(a.jpName) ? (a.name ?? "").Trim() : a.jpName.Trim(),
                modelUrl = string.IsNullOrWhiteSpace(a.modelUrl) ? "-" : a.modelUrl.Trim()
            }).ToList();
            payload["seenVideoCodes"] = NormalizeCodeList(data.seenVideoCodes);
            payload["favoriteCodes"] = NormalizeCodeList(data.favoriteCodes);

            var js = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };
            AtomicWriteAllText(targetPath, FormatJson(js.Serialize(payload)));
        }

        public static WatchlistData ImportWatchlist(
            string sourcePath,
            WatchlistData current,
            bool overwrite,
            out int addedActresses,
            out int addedSeen,
            out int addedFavs)
        {
            addedActresses = 0;
            addedSeen = 0;
            addedFavs = 0;

            string json = File.ReadAllText(sourcePath, Encoding.UTF8);
            var js = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };
            var imported = js.Deserialize<WatchlistData>(json);
            if (imported == null) throw new InvalidDataException("文件不是有效的名单 JSON 格式。");
            SanitizeWatchlist(imported);

            if (imported.top20.Count == 0 && imported.seenVideoCodes.Count == 0 && imported.favoriteCodes.Count == 0)
            {
                throw new InvalidDataException("导入文件中未包含任何女优名单、已看或收藏记录。");
            }

            if (current == null) current = CreateDefaultWatchlist();
            SanitizeWatchlist(current);

            if (overwrite)
            {
                var next = new WatchlistData
                {
                    generatedAt = DateTime.UtcNow.ToString("o"),
                    top20 = imported.top20.Count > 0 ? imported.top20 : current.top20,
                    seenVideoCodes = NormalizeCodeList(imported.seenVideoCodes),
                    favoriteCodes = NormalizeCodeList(imported.favoriteCodes)
                };
                addedActresses = next.top20.Count;
                addedSeen = next.seenVideoCodes.Count;
                addedFavs = next.favoriteCodes.Count;
                SaveWatchlist(next);
                return next;
            }
            else
            {
                var existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in current.top20)
                {
                    if (!string.IsNullOrWhiteSpace(a.jpName)) existingKeys.Add(a.jpName.Trim());
                    if (!string.IsNullOrWhiteSpace(a.name)) existingKeys.Add(a.name.Trim());
                }
                foreach (var a in imported.top20)
                {
                    if (a == null) continue;
                    string nm = (a.name ?? "").Trim();
                    string jp = string.IsNullOrWhiteSpace(a.jpName) ? nm : a.jpName.Trim();
                    if (string.IsNullOrEmpty(nm) && string.IsNullOrEmpty(jp)) continue;
                    if (!existingKeys.Contains(jp) && !existingKeys.Contains(nm))
                    {
                        current.top20.Add(new ActressInfo
                        {
                            rank = current.top20.Count + 1,
                            name = string.IsNullOrEmpty(nm) ? jp : nm,
                            jpName = jp,
                            modelUrl = string.IsNullOrWhiteSpace(a.modelUrl) ? "-" : a.modelUrl.Trim()
                        });
                        existingKeys.Add(jp);
                        if (!string.IsNullOrEmpty(nm)) existingKeys.Add(nm);
                        addedActresses++;
                    }
                }

                var seenSet = new HashSet<string>(current.seenVideoCodes, StringComparer.OrdinalIgnoreCase);
                foreach (var c in imported.seenVideoCodes)
                {
                    string code = (c ?? "").Trim().ToUpperInvariant();
                    if (code.Length > 0 && seenSet.Add(code))
                    {
                        current.seenVideoCodes.Add(code);
                        addedSeen++;
                    }
                }

                var favSet = new HashSet<string>(current.favoriteCodes, StringComparer.OrdinalIgnoreCase);
                foreach (var c in imported.favoriteCodes)
                {
                    string code = (c ?? "").Trim().ToUpperInvariant();
                    if (code.Length > 0 && favSet.Add(code))
                    {
                        current.favoriteCodes.Add(code);
                        addedFavs++;
                    }
                }

                SaveWatchlist(current);
                return current;
            }
        }

        public static string FormatJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return "{}";
            var sb = new StringBuilder(json.Length + 256);
            int indent = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }
                if (ch == '\\' && inString)
                {
                    sb.Append(ch);
                    escaped = true;
                    continue;
                }
                if (ch == '"')
                {
                    inString = !inString;
                    sb.Append(ch);
                    continue;
                }
                if (!inString)
                {
                    if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        indent++;
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(new string(' ', indent * 2));
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                    }
                    else if (ch == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }
}
