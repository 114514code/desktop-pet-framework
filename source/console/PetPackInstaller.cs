// 桌宠形象包安装：把 zip 里的 pet\ 解压到 <PetHome>\dsh-pet\pet\<角色名>\
// 兼容旧平铺包 pet\<角色名>-*：安装时统一归一化为 pet\<角色名>\<角色名>-*
// 安装本身不改 display（切换由控制台「切换形象」调插件 pet-display 接口完成）
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DshPetCenter
{
    public class PetInfo
    {
        public string Id = "";
        public string Name = "";
        public string Display = "";
        public string Source = "";
        public override string ToString()
        {
            string n = string.IsNullOrEmpty(Name) ? Id : Name;
            if (Display == "both" || Display == "desktop") n += "（当前显示）";
            else if (Display == "web") n += "（仅网页）";
            else if (Display == "none") n += "（已隐藏）";
            return n;
        }
    }

    static class PackInstaller
    {
        const long MaxTotalBytes = 512L * 1024 * 1024;
        const long MaxEntryBytes = 200L * 1024 * 1024;
        const int MaxEntries = 2000;

        // 最近一次 Install 装进去的宠物名（id），供界面自动切换用
        public static List<string> LastInstalled = new List<string>();

        // 列出当前用户配置里的所有宠物（main-config.jsonc + pet\<角色>\<角色>-config.json(c)，兼容旧平铺 pet\<角色>-config.json(c)）
        public static List<PetInfo> ListPets()
        {
            List<PetInfo> list = new List<PetInfo>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            string main1 = Path.Combine(Paths.PetHome, @"dsh-pet\main-config.jsonc");
            string main2 = Path.Combine(Paths.PetHome, @"dsh-pet\main-config.json");
            AddPetsFromFile(File.Exists(main1) ? main1 : (File.Exists(main2) ? main2 : null), list, seen);
            string petDir = Path.Combine(Paths.PetHome, @"dsh-pet\pet");
            if (Directory.Exists(petDir))
            {
                List<string> filesNew = new List<string>();
                // 新布局：pet\<角色名>\<角色名>-config.json(c)
                foreach (string d in Directory.GetDirectories(petDir))
                {
                    foreach (string f in Directory.GetFiles(d))
                    {
                        string fn = Path.GetFileName(f);
                        if (Regex.IsMatch(fn, @"^.+?-config\.(json|jsonc)$")) filesNew.Add(f);
                    }
                }
                filesNew.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < filesNew.Count; i++) AddPetsFromFile(filesNew[i], list, seen);
                // 旧布局兼容：pet\<角色名>-config.json(c)
                List<string> filesOld = new List<string>();
                foreach (string f in Directory.GetFiles(petDir))
                {
                    string fn = Path.GetFileName(f);
                    if (Regex.IsMatch(fn, @"^.+?-config\.(json|jsonc)$")) filesOld.Add(f);
                }
                filesOld.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < filesOld.Count; i++) AddPetsFromFile(filesOld[i], list, seen);
            }
            return list;
        }

        static void AddPetsFromFile(string file, List<PetInfo> list, HashSet<string> seen)
        {
            if (file == null) return;
            Dictionary<string, object> cfg;
            try { cfg = ParseJsonc(File.ReadAllText(file, Encoding.UTF8), file); }
            catch { return; }
            object obj;
            if (!cfg.TryGetValue("pets", out obj)) return;
            object[] pets = obj as object[];
            if (pets == null) return;
            for (int i = 0; i < pets.Length; i++)
            {
                Dictionary<string, object> pd = pets[i] as Dictionary<string, object>;
                if (pd == null) continue;
                string id = pd.ContainsKey("id") ? pd["id"] as string : null;
                if (string.IsNullOrEmpty(id) || seen.Contains(id)) continue;
                PetInfo pi = new PetInfo();
                pi.Id = id;
                pi.Name = pd.ContainsKey("name") ? (pd["name"] as string ?? id) : id;
                pi.Display = pd.ContainsKey("display") ? (pd["display"] as string ?? "") : "";
                pi.Source = Path.GetFileName(file);
                seen.Add(id);
                list.Add(pi);
            }
        }

        public static string Install(string zipPath)
        {
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
                throw new InvalidOperationException("找不到压缩包：" + zipPath);

            string petHome = Paths.PetHome;
            string petRoot = Path.Combine(petHome, @"dsh-pet\pet");

            List<string> rels = new List<string>();
            List<ZipArchiveEntry> ents = new List<ZipArchiveEntry>();

            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                int count = 0;
                long total = 0;
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    count++;
                    if (count > MaxEntries) throw new InvalidOperationException("压缩包里文件太多（>" + MaxEntries + "）");
                    if (e.Length > MaxEntryBytes) throw new InvalidOperationException("压缩包里有超大文件（>" + (MaxEntryBytes / 1024 / 1024) + "MB）：" + e.FullName);
                    total += e.Length;
                    if (total > MaxTotalBytes) throw new InvalidOperationException("压缩包解压后太大（>" + (MaxTotalBytes / 1024 / 1024) + "MB）");
                    string full = e.FullName.Replace('\\', '/');
                    if (full.EndsWith("/")) continue;
                    string[] segs = full.Split('/');
                    int pi = -1;
                    for (int i = 0; i < segs.Length; i++)
                    {
                        if (string.Equals(segs[i], "pet", StringComparison.OrdinalIgnoreCase)) { pi = i; break; }
                    }
                    if (pi < 0 || pi + 1 >= segs.Length) continue;
                    StringBuilder rel = new StringBuilder();
                    bool ok = true;
                    for (int i = pi + 1; i < segs.Length; i++)
                    {
                        string seg = segs[i];
                        if (seg.Length == 0 || seg == "." || seg == ".." || !SafeSegment(seg)) { ok = false; break; }
                        if (rel.Length > 0) rel.Append('\\');
                        rel.Append(seg);
                    }
                    if (!ok) throw new InvalidOperationException("压缩包里有非法路径（已拒绝）：" + e.FullName);
                    string relStr = rel.ToString();
                    if (relStr.Length == 0) continue;
                    rels.Add(relStr);
                    ents.Add(e);
                }

                if (rels.Count == 0)
                    throw new InvalidOperationException("压缩包里没有 pet/ 目录（应包含 pet\\<名字>-config.jsonc 与 pet\\<名字>-animation\\<动画>.webm；也接受 pet\\<名字>\\<名字>-config.jsonc 的新布局）");

                Dictionary<string, ZipArchiveEntry> map = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < rels.Count; i++) map[rels[i]] = ents[i];

                List<string> names = new List<string>();
                for (int i = 0; i < rels.Count; i++)
                {
                    string relStr = rels[i];
                    int slash = relStr.IndexOf('\\');
                    string fileOnly;
                    if (slash < 0)
                    {
                        fileOnly = relStr;
                        if (!Regex.IsMatch(fileOnly, @"^.+?-config\.(json|jsonc)$")) continue;
                        string nm = Regex.Replace(fileOnly, @"-config\.(json|jsonc)$", "");
                        if (!IsValidPetId(nm)) throw new InvalidOperationException("宠物名字不合法（不能含 \\ / : 或控制字符，长度 ≤64）：" + nm);
                        if (!names.Contains(nm)) names.Add(nm);
                        continue;
                    }
                    // 新布局 pet\<名字>\<名字>-config.json(c)
                    if (relStr.IndexOf('\\', slash + 1) >= 0) continue;
                    fileOnly = relStr.Substring(slash + 1);
                    if (!Regex.IsMatch(fileOnly, @"^.+?-config\.(json|jsonc)$")) continue;
                    string nmDir = Regex.Replace(fileOnly, @"-config\.(json|jsonc)$", "");
                    if (!IsValidPetId(nmDir)) throw new InvalidOperationException("宠物名字不合法（不能含 \\ / : 或控制字符，长度 ≤64）：" + nmDir);
                    string folder = relStr.Substring(0, slash);
                    if (!string.Equals(folder, nmDir, StringComparison.Ordinal))
                        throw new InvalidOperationException("宠物目录名必须和配置名一致（应为 pet\\" + nmDir + "\\" + fileOnly + "）：" + relStr);
                    if (!names.Contains(nmDir)) names.Add(nmDir);
                }
                if (names.Count == 0)
                    throw new InvalidOperationException("压缩包里没有 pet\\<名字>\\<名字>-config.jsonc 或 pet\\<名字>-config.jsonc");

                // 校验每只宠物：配置能解析、pets 合法、引用的动画都有 webm
                for (int ni = 0; ni < names.Count; ni++)
                {
                    string nm = names[ni];
                    string configRel = nm + "\\" + nm + "-config.jsonc";
                    ZipArchiveEntry ce;
                    if (!map.TryGetValue(configRel, out ce))
                    {
                        configRel = nm + "\\" + nm + "-config.json";
                        if (!map.TryGetValue(configRel, out ce))
                        {
                            configRel = nm + "-config.jsonc";
                            if (!map.TryGetValue(configRel, out ce))
                            {
                                configRel = nm + "-config.json";
                                if (!map.TryGetValue(configRel, out ce))
                                    throw new InvalidOperationException("找不到配置文件：pet\\" + nm + "\\" + nm + "-config.json(c)");
                            }
                        }
                    }

                    string where = "pet\\" + configRel;
                    Dictionary<string, object> cfg = ParseJsonc(ReadEntryText(ce), where);
                    List<string> needed = ValidateConfig(cfg, nm, where);

                    HashSet<string> have = new HashSet<string>(StringComparer.Ordinal);
                    string[] prefixSubs = new string[] { nm + "\\" + nm + "-animation\\webm\\", nm + "-animation\\webm\\" };
                    string[] prefixFlats = new string[] { nm + "\\" + nm + "-animation\\", nm + "-animation\\" };
                    for (int i = 0; i < rels.Count; i++)
                    {
                        string r = rels[i];
                        if (!r.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)) continue;
                        for (int k = 0; k < prefixSubs.Length; k++)
                        {
                            if (r.StartsWith(prefixSubs[k], StringComparison.OrdinalIgnoreCase))
                                have.Add(Path.GetFileNameWithoutExtension(r.Substring(prefixSubs[k].Length)));
                        }
                        for (int k = 0; k < prefixFlats.Length; k++)
                        {
                            if (!r.StartsWith(prefixFlats[k], StringComparison.OrdinalIgnoreCase)) continue;
                            string nameOnly = r.Substring(prefixFlats[k].Length);
                            if (nameOnly.IndexOf('\\') < 0) have.Add(Path.GetFileNameWithoutExtension(nameOnly));
                        }
                    }
                    string[] dirs = new string[] {
                        Path.Combine(petRoot, nm, nm + "-animation", "webm"),
                        Path.Combine(petRoot, nm, nm + "-animation"),
                        Path.Combine(petRoot, nm + "-animation", "webm"),
                        Path.Combine(petRoot, nm + "-animation")
                    };
                    foreach (string dir in dirs)
                    {
                        try
                        {
                            if (Directory.Exists(dir))
                                foreach (string f in Directory.GetFiles(dir, "*.webm"))
                                    have.Add(Path.GetFileNameWithoutExtension(f));
                        }
                        catch { }
                    }
                    if (have.Count == 0)
                    {
                        // 没自带动画目录时会回退到插件内置素材
                        try
                        {
                            string plug = Paths.Plugin();
                            if (plug != null)
                            {
                                string aw = Path.Combine(plug, @"assets\webm");
                                if (Directory.Exists(aw))
                                    foreach (string f in Directory.GetFiles(aw, "*.webm"))
                                        have.Add(Path.GetFileNameWithoutExtension(f));
                            }
                        }
                        catch { }
                    }
                    List<string> miss = new List<string>();
                    foreach (string a in needed) if (!have.Contains(a)) miss.Add(a);
                    if (miss.Count > 0)
                        throw new InvalidOperationException("缺少动画文件（pet\\" + nm + "\\" + nm + "-animation\\）：" + string.Join("、", miss.ToArray()));
                }

                // 备份同名旧文件（新目录 pet\<名字>\ 与旧平铺 pet\<名字>-*）
                try
                {
                    if (Directory.Exists(petRoot))
                    {
                        string bakRoot = Path.Combine(petHome, @"dsh-pet\pet-backups", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                        for (int i = 0; i < names.Count; i++)
                        {
                            string nm = names[i];
                            try
                            {
                                string newDir = Path.Combine(petRoot, nm);
                                if (Directory.Exists(newDir))
                                {
                                    Directory.CreateDirectory(bakRoot);
                                    CopyDir(newDir, Path.Combine(bakRoot, nm));
                                }
                            }
                            catch { }
                            foreach (string item in Directory.GetFileSystemEntries(petRoot, nm + "-*"))
                            {
                                string leaf = Path.GetFileName(item);
                                string dst = Path.Combine(bakRoot, leaf);
                                try
                                {
                                    Directory.CreateDirectory(bakRoot);
                                    if (Directory.Exists(item)) CopyDir(item, dst);
                                    else File.Copy(item, dst, true);
                                }
                                catch { }
                            }
                        }
                    }
                }
                catch { }

                // 写入：统一归一化为新布局 pet\<名字>\<名字>-*
                int written = 0;
                Directory.CreateDirectory(petRoot);
                for (int i = 0; i < rels.Count; i++)
                {
                    string relStr = rels[i];
                    string[] parts = relStr.Split('\\');
                    bool insidePetFolder = false;
                    for (int k = 0; k < names.Count; k++)
                    {
                        if (string.Equals(parts[0], names[k], StringComparison.OrdinalIgnoreCase)) { insidePetFolder = true; break; }
                    }
                    string destRel = relStr;
                    if (!insidePetFolder)
                    {
                        for (int k = 0; k < names.Count; k++)
                        {
                            string nm = names[k];
                            if (relStr.StartsWith(nm + "-", StringComparison.OrdinalIgnoreCase))
                            {
                                destRel = nm + "\\" + relStr;
                                break;
                            }
                        }
                    }
                    string dst = Path.Combine(petRoot, destRel);
                    string dir = Path.GetDirectoryName(dst);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    ents[i].ExtractToFile(dst, true);
                    written++;
                }

                // 插件只认 <名字>-animation\<动画>.webm（不认 webm 子目录）：
                // 把 webm 子目录里的文件复制到上一层，兼容两种包（新布局 pet\<名字>\ 优先，旧平铺也兼容）。
                for (int i = 0; i < names.Count; i++)
                {
                    string nm = names[i];
                    string[] animRoots = new string[] { Path.Combine(petRoot, nm, nm + "-animation"), Path.Combine(petRoot, nm + "-animation") };
                    foreach (string animDir in animRoots)
                    {
                        try
                        {
                            string subDir = Path.Combine(animDir, "webm");
                            if (!Directory.Exists(subDir)) continue;
                            foreach (string f in Directory.GetFiles(subDir, "*.webm"))
                            {
                                string dst2 = Path.Combine(animDir, Path.GetFileName(f));
                                if (!File.Exists(dst2)) File.Copy(f, dst2, false);
                            }
                        }
                        catch { }
                    }
                }

                List<string> installed = new List<string>();
                for (int i = 0; i < names.Count; i++)
                {
                    string nm = names[i];
                    string[] cfgCandidates = new string[] {
                        Path.Combine(petRoot, nm, nm + "-config.jsonc"),
                        Path.Combine(petRoot, nm, nm + "-config.json"),
                        Path.Combine(petRoot, nm + "-config.jsonc"),
                        Path.Combine(petRoot, nm + "-config.json")
                    };
                    bool foundId = false;
                    for (int c = 0; c < cfgCandidates.Length; c++)
                    {
                        if (!File.Exists(cfgCandidates[c])) continue;
                        try
                        {
                            Dictionary<string, object> pc = ParseJsonc(File.ReadAllText(cfgCandidates[c], Encoding.UTF8), nm);
                            object po;
                            object[] pArr = pc.TryGetValue("pets", out po) ? po as object[] : null;
                            if (pArr != null && pArr.Length > 0)
                            {
                                Dictionary<string, object> p0 = pArr[0] as Dictionary<string, object>;
                                if (p0 != null && p0.ContainsKey("id") && p0["id"] is string)
                                {
                                    installed.Add((string)p0["id"]);
                                    foundId = true;
                                    break;
                                }
                            }
                        }
                        catch { }
                    }
                    if (!foundId) installed.Add(nm);
                }
                LastInstalled = installed;
                Util.Tr("形象包安装：" + zipPath + " → 宠物 " + string.Join("、", names.ToArray()) + "，文件 " + written + " 个");
                return "已安装宠物：" + string.Join("、", names.ToArray()) + "（" + written + " 个文件）。";
            }
        }

        static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        static bool IsValidPetId(string v)
        {
            if (v == null || v.Length == 0 || v == "." || v == ".." || v.Length > 64) return false;
            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                if (c == '\\' || c == '/' || c == ':' || c < 32) return false;
            }
            return true;
        }

        static bool SafeSegment(string seg)
        {
            for (int i = 0; i < seg.Length; i++)
            {
                char c = seg[i];
                if (c < 32) return false;
                if ("<>:\"|?*".IndexOf(c) >= 0) return false;
            }
            return true;
        }

        static string ReadEntryText(ZipArchiveEntry e)
        {
            using (Stream s = e.Open())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8, true))
                return sr.ReadToEnd();
        }

        static Dictionary<string, object> ParseJsonc(string text, string where)
        {
            string stripped = StripJsonc(text);
            try
            {
                object obj = new JavaScriptSerializer().DeserializeObject(stripped);
                Dictionary<string, object> d = obj as Dictionary<string, object>;
                if (d == null) throw new InvalidOperationException(where + " 的顶层不是 JSON 对象");
                return d;
            }
            catch (InvalidOperationException) { throw; }
            catch (Exception ex) { throw new InvalidOperationException(where + " 不是合法的 JSON：" + ex.Message); }
        }

        static string StripJsonc(string src)
        {
            StringBuilder sb = new StringBuilder();
            bool inString = false;
            for (int i = 0; i < src.Length; i++)
            {
                char ch = src[i];
                if (inString)
                {
                    sb.Append(ch);
                    if (ch == '\\' && i + 1 < src.Length) sb.Append(src[++i]);
                    else if (ch == '"') inString = false;
                }
                else if (ch == '"') { inString = true; sb.Append(ch); }
                else if (ch == '/' && i + 1 < src.Length && src[i + 1] == '/')
                {
                    sb.Append(' ');
                    while (i + 1 < src.Length && src[i + 1] != '\r' && src[i + 1] != '\n') i++;
                }
                else if (ch == '/' && i + 1 < src.Length && src[i + 1] == '*')
                {
                    int end = src.IndexOf("*/", i + 2);
                    if (end < 0) throw new InvalidOperationException("JSONC 注释没有闭合");
                    sb.Append(' ', end + 2 - i);
                    i = end + 1;
                }
                else sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        static List<string> ValidateConfig(Dictionary<string, object> cfg, string name, string where)
        {
            object objAnims;
            if (!cfg.TryGetValue("animations", out objAnims) || objAnims == null)
                throw new InvalidOperationException(where + " 缺少 animations 段");
            HashSet<string> anims = new HashSet<string>(StringComparer.Ordinal);
            CollectAnims(objAnims, anims);
            if (anims.Count == 0)
                throw new InvalidOperationException(where + " 的 animations 段没有引用任何动画");

            object objPets;
            if (!cfg.TryGetValue("pets", out objPets))
                throw new InvalidOperationException(where + " 缺少 pets 数组");
            object[] pets = objPets as object[];
            if (pets == null || pets.Length == 0)
                throw new InvalidOperationException(where + " 的 pets 必须是非空数组");
            for (int i = 0; i < pets.Length; i++)
            {
                Dictionary<string, object> pd = pets[i] as Dictionary<string, object>;
                if (pd == null) throw new InvalidOperationException(where + " 的 pets[" + i + "] 不是对象");
                object oid;
                string id = pd.TryGetValue("id", out oid) ? oid as string : null;
                if (!IsValidPetId(id)) throw new InvalidOperationException(where + " 的 pets[" + i + "].id 不合法：" + (id == null ? "(空)" : id));
                object osize;
                double size = 0;
                if (pd.TryGetValue("size", out osize) && osize != null)
                {
                    try { size = Convert.ToDouble(osize); } catch { size = 0; }
                }
                if (size <= 0) throw new InvalidOperationException(where + " 的 pets[" + i + "].size 不是正数");
            }
            List<string> outList = new List<string>(anims);
            outList.Sort(StringComparer.Ordinal);
            return outList;
        }

        static void CollectAnims(object anims, HashSet<string> set)
        {
            Dictionary<string, object> d = anims as Dictionary<string, object>;
            if (d == null) return;
            AddStringPool(d, "idle", set);
            AddStringPool(d, "turn", set);
            AddStringPool(d, "drag", set);
            AddStringPool(d, "clicks", set);
            AddStringPool(d, "baifan", set);
            object mov;
            if (d.TryGetValue("moves", out mov))
            {
                Dictionary<string, object> md = mov as Dictionary<string, object>;
                if (md != null)
                {
                    object act;
                    if (md.TryGetValue("actions", out act) && act is object[])
                    {
                        object[] arr = (object[])act;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            Dictionary<string, object> ad = arr[i] as Dictionary<string, object>;
                            if (ad == null) continue;
                            object nm;
                            if (ad.TryGetValue("name", out nm) && nm is string && ((string)nm).Length > 0) set.Add((string)nm);
                        }
                    }
                }
            }
            object cat;
            if (d.TryGetValue("categories", out cat) && cat is object[])
            {
                object[] arr = (object[])cat;
                for (int i = 0; i < arr.Length; i++)
                {
                    Dictionary<string, object> cd = arr[i] as Dictionary<string, object>;
                    if (cd != null) AddStringPool(cd, "actions", set);
                }
            }
            object ev;
            if (d.TryGetValue("events", out ev))
            {
                Dictionary<string, object> ed = ev as Dictionary<string, object>;
                if (ed != null)
                {
                    foreach (KeyValuePair<string, object> kv in ed) AddSlotPool(kv.Value, set);
                }
            }
            object sl;
            if (d.TryGetValue("sleep", out sl) && sl is object[])
            {
                object[] sets = (object[])sl;
                for (int i = 0; i < sets.Length; i++)
                {
                    Dictionary<string, object> sd = sets[i] as Dictionary<string, object>;
                    if (sd == null) continue;
                    AddStringPool(sd, "start", set);
                    AddStringPool(sd, "loop", set);
                    AddStringPool(sd, "end", set);
                }
            }
        }

        static void AddStringPool(Dictionary<string, object> d, string key, HashSet<string> set)
        {
            object v;
            if (!d.TryGetValue(key, out v)) return;
            object[] arr = v as object[];
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                string s = arr[i] as string;
                if (s != null) { if (s.Length > 0) set.Add(s); continue; }
                object[] inner = arr[i] as object[];
                if (inner != null)
                {
                    for (int j = 0; j < inner.Length; j++)
                    {
                        string x = inner[j] as string;
                        if (x != null && x.Length > 0) set.Add(x);
                    }
                }
            }
        }

        static void AddSlotPool(object v, HashSet<string> set)
        {
            object[] arr = v as object[];
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                string s = arr[i] as string;
                if (s != null) { if (s.Length > 0) set.Add(s); continue; }
                object[] inner = arr[i] as object[];
                if (inner != null)
                {
                    for (int j = 0; j < inner.Length; j++)
                    {
                        string x = inner[j] as string;
                        if (x != null && x.Length > 0) set.Add(x);
                    }
                }
            }
        }
    }
}
