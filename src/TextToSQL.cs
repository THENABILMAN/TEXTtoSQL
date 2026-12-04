// TEXTtoSQL by Mohammad Ali Nabil - MIT License
// Offline Text-to-SQL assistant. Compiles with the csc.exe that ships in Windows (C# 5).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Reflection;

// shown in the .exe's Properties > Details (TextToSQL Admin.exe has its own, in Admin.cs)
#if !ADMIN
[assembly: AssemblyTitle("TEXTtoSQL by THENABILMAN")]
[assembly: AssemblyDescription("Offline Text-to-SQL assistant by THENABILMAN")]
[assembly: AssemblyProduct("TEXTtoSQL")]
[assembly: AssemblyCompany("THENABILMAN")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Mohammad Ali Nabil. MIT License.")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
#endif

static class Brand
{
    public const string Name = "TEXTtoSQL", Author = "THENABILMAN", Version = "1.3";
    public const string Line = Name + " by " + Author;
}

static class Paths
{
    public static readonly string Base = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
    public static readonly string Work = Path.Combine(Path.GetTempPath(), "TextToSQL_" + Process.GetCurrentProcess().Id);
    public static string At(params string[] p) { return Path.Combine(new[] { Base }.Concat(p).ToArray()); }
}

// Children die with us, even if this process crashes or the pendrive is pulled out.
static class Job
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, IntPtr i, uint l);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
    static IntPtr h;
    public static void Add(Process p)
    {
        try
        {
            if (h == IntPtr.Zero)
            {
                h = CreateJobObject(IntPtr.Zero, null);
                int size = IntPtr.Size == 8 ? 144 : 112;
                IntPtr mem = Marshal.AllocHGlobal(size);
                for (int i = 0; i < size; i++) Marshal.WriteByte(mem, i, 0);
                Marshal.WriteInt32(mem, 16, 0x2000); // KILL_ON_JOB_CLOSE
                SetInformationJobObject(h, 9, mem, (uint)size);
                Marshal.FreeHGlobal(mem);
            }
            AssignProcessToJobObject(h, p.Handle);
        }
        catch { }
    }
}

class SqlResult { public bool Ok; public string Output = ""; public string Error = ""; }

class Column { public string Name, Type, Ref, RefGuess; public bool Pk, Uni; public List<string> Samples; }
class Table { public string Name; public bool IsView; public List<Column> Cols = new List<Column>(); public long Rows; }

// ------------------------------------------------------------------ sandbox database
class Sandbox
{
    Process server;
    readonly string pipe = "t2s" + Process.GetCurrentProcess().Id;
    string scriptFile;
    public string Db = "";
    public string LoadWarnings = "";
    public List<Table> Tables = new List<Table>();

    public void Start()
    {
        string data = Path.Combine(Paths.Work, "data");
        CopyDir(Paths.At("mariadb", "template"), data);
        string files = Path.Combine(Paths.Work, "files"); Directory.CreateDirectory(files);
        var si = new ProcessStartInfo(Paths.At("mariadb", "bin", "mysqld.exe"),
            "--no-defaults --basedir=\"" + Paths.At("mariadb") + "\" --datadir=\"" + data + "\"" +
            " --skip-networking --enable-named-pipe --socket=" + pipe +
            " --innodb-buffer-pool-size=24M --innodb-log-file-size=8M --key-buffer-size=2M --aria-pagecache-buffer-size=4M" +
            " --performance-schema=OFF --max-connections=10 --table-open-cache=100 --innodb-flush-log-at-trx-commit=0" +
            " --innodb-doublewrite=0 --query-cache-size=0 --secure-file-priv=\"" + files + "\"" +
            " --character-set-server=utf8mb4 --lower-case-table-names=1 --log-error=\"" + Path.Combine(Paths.Work, "db.log") + "\"" +
            " --sql-mode=NO_ZERO_IN_DATE,NO_ZERO_DATE,NO_ENGINE_SUBSTITUTION");
        si.UseShellExecute = false; si.CreateNoWindow = true;
        server = Process.Start(si); Job.Add(server);
        for (int i = 0; i < 240; i++)
        {
            if (server.HasExited) throw new Exception("The built-in database could not start. Log: " + SafeRead(Path.Combine(Paths.Work, "db.log")));
            if (Client("SELECT 1;", "", false, 10).Ok) return;
            Thread.Sleep(250);
        }
        throw new Exception("The built-in database did not start in time.");
    }
    static string SafeRead(string f) { try { return File.ReadAllText(f); } catch { return ""; } }
    static void CopyDir(string a, string b)
    {
        Directory.CreateDirectory(b);
        foreach (var f in Directory.GetFiles(a)) { var t = Path.Combine(b, Path.GetFileName(f)); File.Copy(f, t, true); File.SetAttributes(t, FileAttributes.Normal); }
        foreach (var d in Directory.GetDirectories(a)) CopyDir(d, Path.Combine(b, Path.GetFileName(d)));
    }

    // mode "" = raw tab separated, "-t -vv" = pretty tables
    SqlResult Client(string sql, string extra, bool useDb, int seconds)
    {
        var si = new ProcessStartInfo(Paths.At("mariadb", "bin", "mysql.exe"),
            "--no-defaults --sandbox --protocol=pipe --socket=" + pipe + " -uroot --default-character-set=utf8mb4 " + extra + (useDb && Db != "" ? " \"" + Db + "\"" : ""));
        si.UseShellExecute = false; si.CreateNoWindow = true;
        si.RedirectStandardInput = si.RedirectStandardOutput = si.RedirectStandardError = true;
        si.StandardOutputEncoding = si.StandardErrorEncoding = new UTF8Encoding(false);
        var r = new SqlResult();
        using (var p = Process.Start(si))
        {
            Job.Add(p);
            var so = new StringBuilder(); var se = new StringBuilder();
            p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (so) if (so.Length < 400000) so.Append(e.Data).Append('\n'); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (se) if (se.Length < 20000) se.Append(e.Data).Append('\n'); };
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            var bytes = new UTF8Encoding(false).GetBytes(sql + "\n");
            var writer = new Thread(() => { try { p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length); p.StandardInput.BaseStream.Flush(); p.StandardInput.Close(); } catch { } });
            writer.IsBackground = true; writer.Start();
            if (!p.WaitForExit(seconds * 1000)) { try { p.Kill(); } catch { } r.Error = "The query took longer than " + seconds + " seconds and was stopped."; return r; }
            p.WaitForExit();
            r.Output = so.ToString(); r.Error = se.ToString().Trim(); r.Ok = p.ExitCode == 0;
        }
        return r;
    }

    // any statements, with any client options (used by TextToSQL Admin)
    public SqlResult Exec(string sql, string extra, int seconds) { return Client(sql, extra, true, seconds); }

    public List<string[]> Rows(string sql)
    {
        var r = Client(sql, "-N --batch", true, 30);
        return r.Output.Split('\n').Where(l => l.Length > 0).Select(l => l.TrimEnd('\r').Split('\t')).ToList();
    }

    static string Adapt(string s)
    {
        s = Regex.Replace(s, @"utf8mb4_0900\w*|utf8mb4_unicode_520_ci", "utf8mb4_general_ci");
        s = Regex.Replace(s, @"DEFINER\s*=\s*\S+?@\S+", "", RegexOptions.IgnoreCase);
        if (Regex.IsMatch(s, @"^\s*PRAGMA\b", RegexOptions.IgnoreCase | RegexOptions.Multiline) || Regex.IsMatch(s, @"\bAUTOINCREMENT\b", RegexOptions.IgnoreCase))
        {   // SQLite dump
            s = Regex.Replace(s, @"^\s*PRAGMA\b[^;]*;", "", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            s = Regex.Replace(s, @"\bAUTOINCREMENT\b", "AUTO_INCREMENT", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"BEGIN\s+TRANSACTION", "START TRANSACTION", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bTEXT(\s+(?:NOT\s+NULL\s+)?(?:PRIMARY\s+KEY|UNIQUE))", "VARCHAR(255)$1", RegexOptions.IgnoreCase);
            s = "SET sql_mode='ANSI_QUOTES';\n" + s;
        }
        if (Regex.IsMatch(s, @"\bVARCHAR2\b", RegexOptions.IgnoreCase)) s = "SET sql_mode='ORACLE';\n" + s;   // Oracle script
        s = Regex.Replace(s, @"^\s*GO\s*$", "", RegexOptions.IgnoreCase | RegexOptions.Multiline);           // SQL Server
        s = Regex.Replace(s, @"\bNVARCHAR\b", "VARCHAR", RegexOptions.IgnoreCase);
        return s;
    }

    public void Load(string file)
    {
        string text;
        using (var sr = new StreamReader(file, new UTF8Encoding(false), true)) text = sr.ReadToEnd();
        scriptFile = Path.Combine(Paths.Work, "load.sql");
        File.WriteAllText(scriptFile, Adapt(text), new UTF8Encoding(false));
        Reset();
        if (Db == "") throw new Exception("No tables were found in this file.\n" + LoadWarnings);
        ReadSchema();
    }

    public void Reset()
    {
        Db = "";
        var drop = new StringBuilder("SET FOREIGN_KEY_CHECKS=0;\n");
        foreach (var d in Rows("SELECT schema_name FROM information_schema.schemata WHERE schema_name NOT IN ('mysql','information_schema','performance_schema','sys')"))
            drop.Append("DROP DATABASE `" + d[0] + "`;\n");
        foreach (var u in Rows("SELECT User, Host, is_role FROM mysql.user WHERE User NOT IN ('root','mariadb.sys','','PUBLIC')"))
            drop.Append(u.Length > 2 && u[2] == "Y" ? "DROP ROLE IF EXISTS `" + u[0] + "`;\n" : "DROP USER IF EXISTS '" + u[0] + "'@'" + u[1] + "';\n");
        drop.Append("CREATE DATABASE userdb CHARACTER SET utf8mb4;\nUSE userdb;\n");
        var r = Client(drop + "SET FOREIGN_KEY_CHECKS=0;\nSTART TRANSACTION;\n" + File.ReadAllText(scriptFile) + "\n;COMMIT;", "--force", false, 300);
        LoadWarnings = r.Error;
        var best = Rows("SELECT table_schema, COUNT(*) c FROM information_schema.tables WHERE table_schema NOT IN ('mysql','information_schema','performance_schema','sys') GROUP BY table_schema ORDER BY c DESC LIMIT 1");
        Db = best.Count > 0 ? best[0][0] : "";
    }

    public void ReadSchema()
    {
        Tables.Clear();
        foreach (var t in Rows("SELECT table_name, table_type, IFNULL(table_rows,0) FROM information_schema.tables WHERE table_schema=DATABASE() ORDER BY create_time, table_name"))
            Tables.Add(new Table { Name = t[0], IsView = t[1] == "VIEW", Rows = long.Parse(t[2]) });
        foreach (var c in Rows("SELECT table_name, column_name, column_type, column_key FROM information_schema.columns WHERE table_schema=DATABASE() ORDER BY table_name, ordinal_position"))
        {
            var t = Tables.FirstOrDefault(x => x.Name.Equals(c[0], StringComparison.OrdinalIgnoreCase));
            if (t != null) t.Cols.Add(new Column { Name = c[1], Type = Regex.Replace(c[2], @"^(int|bigint|smallint|tinyint)\(\d+\)", "$1").ToUpperInvariant().StartsWith("ENUM") ? c[2] : Regex.Replace(c[2], @"^(int|bigint|smallint|tinyint)\(\d+\)", "$1").ToUpperInvariant(), Pk = c.Length > 3 && c[3] == "PRI", Uni = c.Length > 3 && c[3] == "UNI" });
        }
        foreach (var k in Rows("SELECT table_name, column_name, referenced_table_name, referenced_column_name FROM information_schema.key_column_usage WHERE table_schema=DATABASE() AND referenced_table_name IS NOT NULL"))
        {
            var t = Tables.FirstOrDefault(x => x.Name.Equals(k[0], StringComparison.OrdinalIgnoreCase));
            var c = t == null ? null : t.Cols.FirstOrDefault(x => x.Name == k[1]);
            if (c != null) c.Ref = k[2] + "." + k[3];
        }
        // links that the script did not declare: Assigned_Employee_ID -> employee.Employee_ID
        foreach (var t in Tables) foreach (var c in t.Cols.Where(x => x.Ref == null))
            foreach (var o in Tables.Where(x => x != t && !x.IsView))
            {
                var pks = o.Cols.Where(x => x.Pk).ToList();
                if (pks.Count != 1 || pks[0].Name.Length < 4) continue;
                if (c.Name.Equals(pks[0].Name, StringComparison.OrdinalIgnoreCase) && c.Pk && t.Cols.Count(x => x.Pk) == 1) continue;
                if (c.Name.Equals(pks[0].Name, StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith("_" + pks[0].Name, StringComparison.OrdinalIgnoreCase)) c.RefGuess = o.Name + "." + pks[0].Name;
            }
        // a few sample values of text columns that hold categories
        foreach (var t in Tables.Where(x => !x.IsView))
        {
            foreach (var c in t.Cols)
            {
                if (c.Pk || c.Ref != null || !Regex.IsMatch(c.Type, "CHAR|TEXT", RegexOptions.IgnoreCase)) continue;
                if (Regex.IsMatch(c.Name, "email|phone|address|comment|password|descr", RegexOptions.IgnoreCase)) continue;
                var v = Rows("SELECT DISTINCT `" + c.Name + "` FROM (SELECT `" + c.Name + "` FROM `" + t.Name + "` LIMIT 5000) z WHERE `" + c.Name + "` IS NOT NULL LIMIT 9").Select(x => x[0]).ToList();
                bool category = v.Count > 0 && v.Count <= 6;
                if (v.Count > 0 && v.All(x => x.Length <= 24)) c.Samples = category ? v : v.Take(1).ToList();
            }
        }
    }

    public static string One(Table t, bool samples)
    {
        var parts = t.Cols.Select(c => c.Name + " " + c.Type + (c.Pk ? " PK" : "") + (c.Ref != null ? " -> " + c.Ref : c.RefGuess != null ? " -> " + c.RefGuess : "") +
            (samples && c.Samples != null && c.Samples.Count > 0 ? " [" + string.Join(", ", c.Samples.Select(x => "'" + x + "'")) + (c.Samples.Count == 1 ? ", ..." : "") + "]" : ""));
        return t.Name + (t.IsView ? " (view)" : "") + "(" + string.Join(", ", parts) + ")";
    }

    // Whole schema when it is small; otherwise only the tables that match the question.
    public string SchemaText(string question, int budgetChars)
    {
        foreach (bool samples in new[] { true, false })
        {
            var all = string.Join("\n", Tables.Select(t => One(t, samples)));
            if (all.Length <= budgetChars) return all;
        }
        var q = new HashSet<string>(Knowledge.Tokens(question));
        var score = Tables.ToDictionary(t => t, t => Knowledge.Tokens(t.Name).Sum(w => q.Contains(w) ? 5.0 : 0) +
            t.Cols.Sum(c => Regex.IsMatch(question, @"\b" + Regex.Escape(c.Name) + @"\b", RegexOptions.IgnoreCase) ? 3.0 : Knowledge.Tokens(c.Name).Any(q.Contains) ? 0.5 : 0));
        foreach (var t in Tables.Where(x => score[x] >= 3).ToList())   // keep neighbours for joins
            foreach (var c in t.Cols) { var rf = c.Ref ?? c.RefGuess; if (rf != null) { var o = Tables.FirstOrDefault(x => rf.StartsWith(x.Name + ".", StringComparison.OrdinalIgnoreCase)); if (o != null) score[o] += 1; } }
        var pick = new List<Table>(); int len = 0;
        foreach (var t in Tables.OrderByDescending(x => score[x])) { int l = One(t, false).Length; if (len + l > budgetChars && pick.Count > 0) continue; pick.Add(t); len += l; }
        return string.Join("\n", Tables.Where(pick.Contains).Select(t => One(t, false)));
    }

    public SqlResult Run(string sql)
    {
        bool read = IsReadOnly(sql);
        // a trigger or procedure that raises its own error is tested with statements that must fail:
        // run past them, and count only the other errors
        bool signal = !read && Regex.IsMatch(sql, @"\bSIGNAL\s+SQLSTATE\b", RegexOptions.IgnoreCase);
        var r = Client("SET SESSION max_statement_time=12; " + (read ? "SET SESSION sql_select_limit=300; " : "") + "\n" + sql, "-t -vv" + (signal ? " --force" : ""), true, 25);
        if (signal && !r.Error.StartsWith("The query took"))
        {   // with --force the client exits with 0 even after errors, so read the ERROR lines
            var lines = r.Error.Replace("\r", "").Split('\n').Where(l => l.StartsWith("ERROR")).ToList();
            var other = lines.Where(l => !l.StartsWith("ERROR 1644")).ToList();
            r.Ok = other.Count == 0; r.Error = string.Join("\n", other);
            if (lines.Count > other.Count)
                r.Output += "\nRaised by the SIGNAL, as the test expects:\n" + string.Join("\n", lines.Where(l => l.StartsWith("ERROR 1644")).Select(l => Regex.Replace(l, @"^ERROR 1644 \(\w+\) at line \d+:\s*", "  "))) + "\n";
        }
        return r;
    }
    // strict GROUP BY check, as taught in Lab Manual 04
    public SqlResult RunStrict(string sql)
    {
        return Client("SET SESSION max_statement_time=12; SET SESSION sql_select_limit=1; SET SESSION sql_mode=CONCAT(@@sql_mode,',ONLY_FULL_GROUP_BY');\n" + sql, "--batch", true, 25);
    }
    public static bool IsReadOnly(string sql)
    {
        var s = Regex.Replace(sql, @"--[^\n]*|/\*.*?\*/", " ", RegexOptions.Singleline);
        return !Regex.IsMatch(s, @"(^|;)\s*(INSERT|UPDATE|DELETE|REPLACE|ALTER|CREATE|DROP|TRUNCATE|RENAME|GRANT|REVOKE|CALL|SET|DELIMITER|START|BEGIN|COMMIT)\b", RegexOptions.IgnoreCase);
    }
    public void Stop()
    {
        try { if (server != null && !server.HasExited) { Client("SHUTDOWN;", "", false, 5); if (!server.WaitForExit(4000)) server.Kill(); server.WaitForExit(2000); } } catch { }
        for (int i = 0; i < 10; i++) { try { if (Directory.Exists(Paths.Work)) Directory.Delete(Paths.Work, true); return; } catch { Thread.Sleep(200); } }
    }
}

// ------------------------------------------------------------------ lab manual examples
class Example { public string Q, Sql; public Dictionary<string, int> Tok; }
class Knowledge
{
    readonly List<Example> items = new List<Example>();
    readonly Dictionary<string, double> idf = new Dictionary<string, double>();
    static readonly HashSet<string> Stop = new HashSet<string>("a an the of to in on for and or with by from is are be that this who whose which write sql query command statement display show list find get give me all table tables using use named output column columns only have has their its it as each data".Split(' '));

    public static List<string> Tokens(string s)
    {
        s = Regex.Replace(s, @"([a-z])([A-Z])", "$1 $2").ToLowerInvariant();
        var r = new List<string>();
        foreach (Match m in Regex.Matches(s, @"[a-z]+"))
        {
            var w = m.Value; if (Stop.Contains(w)) continue;
            if (w.Length > 5 && w.EndsWith("ies")) w = w.Substring(0, w.Length - 3) + "y";
            else if (w.Length > 5 && w.EndsWith("ing")) w = w.Substring(0, w.Length - 3);
            else if (w.Length > 4 && w.EndsWith("ed")) w = w.Substring(0, w.Length - 2);
            else if (w.Length > 3 && w.EndsWith("s") && !w.EndsWith("ss")) w = w.Substring(0, w.Length - 1);
            if (w.Length > 4 && w.EndsWith("e")) w = w.Substring(0, w.Length - 1);
            r.Add(w);
        }
        return r;
    }
    public Knowledge(string file)
    {
        if (!File.Exists(file)) return;
        Example cur = null; var sql = new StringBuilder(); string k = "";
        Action flush = () =>
        {
            if (cur != null && sql.Length > 0)
            {
                cur.Sql = sql.ToString().Trim(); cur.Tok = Tokens(cur.Q + " " + k).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count()); items.Add(cur);
            }
            cur = null; sql.Clear(); k = "";
        };
        foreach (var line in File.ReadAllLines(file))
        {
            if (line.StartsWith("//")) continue;
            if (line.StartsWith("Q: ")) { flush(); cur = new Example { Q = line.Substring(3).Trim() }; }
            else if (line.StartsWith("K: ")) k = line.Substring(3);
            else if (line.Trim() == "") flush();
            else sql.AppendLine(line);
        }
        flush();
        foreach (var w in items.SelectMany(i => i.Tok.Keys).Distinct()) idf[w] = Math.Log(1.0 + items.Count / (double)items.Count(i => i.Tok.ContainsKey(w)));
    }
    public List<Example> Best(string q, int n, Func<string, bool> fits)
    {
        var qt = Tokens(q).Distinct().ToList();
        return items.Select(i => new { i, s = qt.Sum(w => i.Tok.ContainsKey(w) ? idf[w] : 0) / Math.Sqrt(4 + i.Tok.Count) * (fits(i.Sql) ? 1.2 : 1) })
            .OrderByDescending(x => x.s).Where(x => x.s > 0).Take(n).Select(x => x.i).Reverse().ToList();
    }
}

// ------------------------------------------------------------------ language model
class Llm
{
    Process server; int port;
    readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    public volatile bool Cancel;

    static int Cores()
    {
        try
        {
            int n = 0;
            using (var s = new System.Management.ManagementObjectSearcher("select NumberOfCores from Win32_Processor"))
                foreach (var o in s.Get()) n += Convert.ToInt32(o["NumberOfCores"]);
            if (n > 0) return Math.Max(1, Math.Min(n, 8));
        }
        catch { }
        return Math.Max(1, Environment.ProcessorCount / 2);
    }
    public void Start()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        string model = Directory.GetFiles(Paths.At("model"), "*.gguf").OrderBy(x => x).FirstOrDefault();
        if (model == null) throw new Exception("No .gguf file in the model folder.");
        string t = Environment.GetEnvironmentVariable("T2S_THREADS");
        // --no-mmap: read the model once into RAM, so a slow pendrive is never read again while answering
        var si = new ProcessStartInfo(Paths.At("engine", "llama-server.exe"),
            "-m \"" + model + "\" -c 4608 -np 1 -b 512 -ub 128 -t " + (string.IsNullOrEmpty(t) ? Cores().ToString() : t) +
            " -ngl 0 --no-mmap --cache-ram 0 --no-webui --host 127.0.0.1 --port " + port);
        si.WorkingDirectory = Paths.At("engine");
        si.UseShellExecute = false; si.CreateNoWindow = true; si.RedirectStandardError = si.RedirectStandardOutput = true;
        server = Process.Start(si); Job.Add(server);
        var log = new StringBuilder();
        DataReceivedEventHandler h = (s, e) => { if (e.Data != null) lock (log) { log.AppendLine(e.Data); if (log.Length > 8000) log.Remove(0, 4000); } };
        server.ErrorDataReceived += h; server.OutputDataReceived += h; server.BeginErrorReadLine(); server.BeginOutputReadLine();
        for (int i = 0; i < 2400; i++)
        {
            if (server.HasExited) { string s; lock (log) s = log.ToString(); throw new Exception("The model could not start (not enough free memory?). Close other programs and try again.\n" + s); }
            try { var r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/health"); r.Proxy = null; r.Timeout = 3000; using (var x = (HttpWebResponse)r.GetResponse()) if (x.StatusCode == HttpStatusCode.OK) return; }
            catch (WebException) { }
            Thread.Sleep(250);
        }
        throw new Exception("The model took too long to load.");
    }
    public string Complete(string prompt, int max, double temp, string[] stop, Action<string> onText)
    {
        var body = new Dictionary<string, object> { { "prompt", prompt }, { "n_predict", max }, { "temperature", temp }, { "top_p", 0.9 }, { "seed", 7 }, { "stop", stop }, { "stream", true }, { "cache_prompt", true } };
        var data = Encoding.UTF8.GetBytes(js.Serialize(body));
        var rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/completion");
        rq.Method = "POST"; rq.ContentType = "application/json"; rq.Proxy = null; rq.Timeout = rq.ReadWriteTimeout = 30 * 60 * 1000;
        using (var s = rq.GetRequestStream()) s.Write(data, 0, data.Length);
        var sb = new StringBuilder();
        using (var rs = rq.GetResponse())
        using (var rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8))
        {
            string line;
            while ((line = rd.ReadLine()) != null)
            {
                if (Cancel) { rq.Abort(); throw new OperationCanceledException(); }
                if (!line.StartsWith("data: ")) continue;
                var o = js.Deserialize<Dictionary<string, object>>(line.Substring(6));
                object c; if (o.TryGetValue("content", out c)) { sb.Append(c); if (onText != null) onText((string)c); }
                object st; if (o.TryGetValue("stop", out st) && st is bool && (bool)st) break;
            }
        }
        return sb.ToString();
    }
    public void Stop() { try { if (server != null && !server.HasExited) server.Kill(); } catch { } }
}

// ------------------------------------------------------------------ question -> checked answer
class Answer { public string Question, Sql = "", Text = "", Output = "", Error = ""; public List<string> Notes = new List<string>(); public bool IsText, Ok; public int Tries; public double Seconds; }

class Assistant
{
    public readonly Sandbox Db = new Sandbox(); public readonly Llm Llm = new Llm();
    public readonly Knowledge Know = new Knowledge(Paths.At("knowledge", "manual_examples.txt"));
    // harder patterns, kept apart so that ordinary questions retrieve exactly the same lab examples as before
    public readonly Knowledge Advanced = new Knowledge(Paths.At("knowledge", "advanced_examples.txt"));
    static bool IsAdvanced(string q)
    {
        return Regex.IsMatch(q, @"\b(test (it|this)|SIGNAL|derived table|subquery in the FROM|window function|RANK|DENSE_RANK|ROW_NUMBER|PARTITION BY|running total|cumulative|recursive|hierarchy|at any depth|percentage|percent of|share of|per hour|per unit|multiply(ing)?|second highest|top \d+ (per|in each|of each|of every)|in each .* rank|conditional aggregat|NOT EXISTS|never|LAG|LEAD)\b", RegexOptions.IgnoreCase)
            || Regex.IsMatch(q, @"\bcontains?\s+'[^']+'\s*,?\s*(or|,)", RegexOptions.IgnoreCase);
    }
    public bool KeepChanges; readonly List<string> kept = new List<string>();
    const int SchemaBudget = 6500;

    const string Rules =
        "You are a MySQL/MariaDB expert for a university database lab. Write SQL that answers the question exactly.\n" +
        "Rules:\n" +
        "- Use only tables and columns that exist in the schema. Join on the links marked ->. Join every table whose columns you use.\n" +
        "- Select exactly the requested columns in the requested order, with the requested aliases.\n" +
        "- Apply every condition, sort and join type in the question, and nothing else. Keep names given in the question.\n" +
        "- Numbers have no commas: 30,000 is 30000. Use IS NULL / IS NOT NULL for null tests. YEAR(col) = 2022 for a year.\n" +
        "- at least = >=, at most = <=, more than = >, less than = <. Filter groups with HAVING, rows with WHERE.\n" +
        "- 'increase by 10%' means col * 1.10, 'reduce by 50' means col - 50. Use LEFT JOIN only when unmatched rows must appear.\n" +
        "- Every selected column that is not aggregated must be in GROUP BY.\n" +
        "- MySQL has no FULL OUTER JOIN: use LEFT JOIN UNION RIGHT JOIN. Use DELIMITER $$ for procedures, functions and triggers.\n" +
        "- Do not add USE, comments or explanations.\n";

    string System(string q) { return System(q, null); }
    string System(string q, string schema) { return "<|im_start|>system\n" + Rules + "\nSchema of database " + Db.Db + " (PK = primary key, -> = foreign key, [..] = values in the data):\n" + (schema ?? Db.SchemaText(q, SchemaBudget)) + "<|im_end|>\n"; }

    public void Open(string file) { kept.Clear(); Db.Load(file); }
    public void Warm() { try { Llm.Complete(System("") + "<|im_start|>user\n", 1, 0, new string[0], null); } catch (WebException) { } }
    public void ResetDb() { kept.Clear(); Db.Reset(); Db.ReadSchema(); }
    // a change made outside Ask (TextToSQL Admin's Go button): replayed whenever the database is restored
    public void Keep(string sql) { kept.Add(sql); }

    static bool IsConcept(string q)
    {
        var s = q.Trim();
        if (Regex.IsMatch(s, @"\b(write|display|show|list|find|retrieve|create|update|delete|insert|add|modify|query to|sql (query|command|statement) to)\b", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(s, @"^(what is (a|an|the difference)|explain|define|why|difference between)", RegexOptions.IgnoreCase)) return false;
        return Regex.IsMatch(s, @"^(explain|define|why|describe the (difference|concept)|difference between|what is (a|an) |what('s| is) the difference|what does|what are (the )?(types|rules|advantages)|compare|when (should|do|would))|\b(1NF|2NF|3NF|BCNF|normaliz)", RegexOptions.IgnoreCase);
    }

    static string Clean(string s)
    {
        s = s.Trim();
        int f = s.IndexOf("```", StringComparison.Ordinal); if (f >= 0) s = s.Substring(0, f);
        s = Regex.Replace(s, @"^\s*USE\s+[`\w]+\s*;", "", RegexOptions.IgnoreCase | RegexOptions.Multiline).Trim();
        s = Regex.Replace(s, @"^\s*(SHUTDOWN|DROP\s+DATABASE)\b[^;]*;", "", RegexOptions.IgnoreCase | RegexOptions.Multiline).Trim();
        if (s.Length > 0 && !s.EndsWith(";") && !Regex.IsMatch(s, @"DELIMITER\s+;\s*$", RegexOptions.IgnoreCase)) s += ";";
        // procedure written without DELIMITER
        if (!Regex.IsMatch(s, @"^\s*DELIMITER\b", RegexOptions.IgnoreCase | RegexOptions.Multiline))
        {
            var m = Regex.Match(s, @"\bCREATE\s+(OR\s+REPLACE\s+)?(PROCEDURE|FUNCTION|TRIGGER)\b", RegexOptions.IgnoreCase);
            int e = s.LastIndexOf("END;", StringComparison.OrdinalIgnoreCase);
            if (m.Success && e > m.Index && !Regex.IsMatch(s.Substring(e), @"IF|CASE|LOOP|WHILE", RegexOptions.IgnoreCase))
                s = s.Substring(0, m.Index) + "DELIMITER $$\n" + s.Substring(m.Index, e - m.Index) + "END $$\nDELIMITER ;" + s.Substring(e + 4);
        }
        else if (Regex.Matches(s, @"^\s*DELIMITER\b", RegexOptions.IgnoreCase | RegexOptions.Multiline).Count % 2 == 1)
        {
            s = s.TrimEnd(); if (s.EndsWith("END;", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 1) + " $$";
            s += "\nDELIMITER ;";
        }
        return s;
    }

    // Things the question asks for literally that can be checked without understanding it.
    List<string> Lint(string q, string sql)
    {
        var bad = new List<string>();
        string noStr = Regex.Replace(sql, @"'[^']*'", "''");
        Func<string, bool> has = w => Regex.IsMatch(sql, @"(?<![A-Za-z0-9_])" + Regex.Replace(Regex.Escape(w), @"(\\ )+", @"\s+") + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase);
        foreach (Match m in Regex.Matches(q, @"\b(?:aliased as|alias(?:ed)? it as|renamed? as|with (?:the )?alias|named|called|labell?ed as|display(?:ed)? as)\s+[""'`]?([A-Za-z]\w*_\w+|[A-Z][a-z]+[A-Z]\w*)", RegexOptions.IgnoreCase))
            if (!has(m.Groups[1].Value)) bad.Add("the name " + m.Groups[1].Value + " requested in the question is missing");
        foreach (var c in Db.Tables.SelectMany(t => t.Cols).Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Where(n => n.Contains("_")))
            if (Regex.IsMatch(q, @"(?<!\w)" + Regex.Escape(c) + @"(?!\w)", RegexOptions.IgnoreCase) && !has(c) && !has("*")) bad.Add("the column " + c + " named in the question is not used");
        foreach (var w in new[] { "RIGHT JOIN", "LEFT JOIN", "CROSS JOIN", "UNION ALL", "UNION", "INTERSECT", "EXCEPT", "NOT EXISTS", "EXISTS", "NOT IN", "BETWEEN", "DISTINCT", "HAVING", "CASE", "ANY", "PROCEDURE", "TRIGGER", "FUNCTION", "VIEW", "INDEX" })
        {
            bool asked = Regex.IsMatch(q, @"\b" + w + @"\b") || (w.Length > 5 && Regex.IsMatch(q, @"\b(using|use)( an?| the)? " + w + @"\b", RegexOptions.IgnoreCase))
                || (w == "PROCEDURE" && Regex.IsMatch(q, "create.*procedure", RegexOptions.IgnoreCase)) || (w == "TRIGGER" && Regex.IsMatch(q, @"create.*\btrigger\b", RegexOptions.IgnoreCase)) || (w == "VIEW" && Regex.IsMatch(q, @"create.*\bview\b", RegexOptions.IgnoreCase));
            if (asked && !has(w)) bad.Add("the question asks for " + w);
        }
        var only = Regex.Matches(q, @"\b(?:from|of|in|across all records in) the (\w+) table\b", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups[1].Value.ToLower()).Distinct().ToList();
        if (only.Count == 1 && Db.Tables.Any(t => t.Name.Equals(only[0], StringComparison.OrdinalIgnoreCase)) && Regex.IsMatch(sql, @"\bJOIN\b", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(q, @"join|tables|related|along with", RegexOptions.IgnoreCase)
            && !Db.Tables.Any(t => !t.Name.Equals(only[0], StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(q, @"\b" + Regex.Escape(t.Name) + @"s?\b", RegexOptions.IgnoreCase)))
            bad.Add("use only the table " + only[0] + ", without any JOIN");
        foreach (var w in new[] { "PROCEDURE", "FUNCTION", "TRIGGER", "VIEW" })
            if (Regex.IsMatch(sql, @"^\s*CREATE\s+(OR\s+REPLACE\s+)?" + w, RegexOptions.IgnoreCase | RegexOptions.Multiline) && !Regex.IsMatch(q, w + "|routine|automatic", RegexOptions.IgnoreCase))
                bad.Add("no " + w + " was asked for, answer with a plain statement");
        var verb = Regex.Match(q, @"^\W*(?:Write (?:an? |the )?(?:SQL |MySQL )?(?:command|query|statement)s? to )?(give|increase|decrease|reduce|raise|update|change|set|delete|remove|insert|add|modify|rename|drop|create)\b", RegexOptions.IgnoreCase);
        if (verb.Success && Regex.IsMatch(sql, @"^\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(q, @"^\W*(give|create)( me)? (a|an|the) (list|report|summary)", RegexOptions.IgnoreCase))
            bad.Add("the question asks to change the database, so a SELECT is wrong (use UPDATE, DELETE, INSERT, ALTER or CREATE)");
        bool select = Regex.IsMatch(sql, @"^\s*(\(|WITH|SELECT)", RegexOptions.IgnoreCase);
        if (select)
        {
            int lastOrder = sql.LastIndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase);
            if (Regex.IsMatch(q, @"\b(sort|sorted|order(ed)? (by|the)|alphabetical(ly)?)\b", RegexOptions.IgnoreCase) && lastOrder < 0) bad.Add("ORDER BY is missing");
            if (Regex.IsMatch(q, @"\bdescending\b|highest first", RegexOptions.IgnoreCase) && !has("DESC")) bad.Add("the sort must be DESC");
            if (!Regex.IsMatch(q, @"\bdescending\b|\bDESC\b|highest|largest|most|top|latest|newest|recent|last|max|desc", RegexOptions.IgnoreCase) && Regex.IsMatch(q, "ascending|alphabetical", RegexOptions.IgnoreCase) && has("DESC")) bad.Add("the sort must be ascending");
        }
        if (!has("SIGNAL"))   // in a SIGNAL trigger the comparison is the opposite of the rule it protects
        foreach (Match m in Regex.Matches(q, @"\b(at least|at most|more than|greater than|less than|fewer than|over|exceed(?:s|ing)?)\s+(?:BDT|\$|Tk\.?)?\s*([\d][\d,]*(?:\.\d+)?)", RegexOptions.IgnoreCase))
        {
            string n = Regex.Escape(m.Groups[2].Value.Replace(",", "")); string w = m.Groups[1].Value.ToLower();
            string want = w == "at least" ? ">=" : w == "at most" ? "<=" : w.StartsWith("less") || w.StartsWith("few") ? "<" : ">";
            var f = Regex.Match(noStr, @"(>=|<=|<>|>|<|=)\s*" + n + @"(?:\.0+)?(?![\d.])");
            if (f.Success && f.Groups[1].Value != want && f.Groups[1].Value != "=") bad.Add("'" + m.Value + "' means " + want + " " + m.Groups[2].Value.Replace(",", ""));
        }
        foreach (Match m in Regex.Matches(q, @"(?<![A-Za-z])['""‘“]([^'""‘’“”]{2,40})['""’”](?![A-Za-z])"))
            if (sql.IndexOf(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase) < 0) bad.Add("the value '" + m.Groups[1].Value + "' is missing");
        // a rate or multiplier stated in the question must be in the SQL
        string qn = Regex.Replace(q, @"['""‘“][^'""‘’“”]*['""’”]", " ");
        var nums = new HashSet<decimal>(Regex.Matches(noStr, @"(?<![\w.])\d+(?:\.\d+)?(?![\w.])").Cast<Match>().Select(m => decimal.Parse(m.Value, CultureInfo.InvariantCulture)));
        foreach (Match m in Regex.Matches(qn, @"(?<![\w.,])(\d[\d,]*(?:\.\d+)?)\s*(?:BDT|Tk\.?|taka|USD|dollars?)?\s*(?:per|an?|each|for each)\s+(?:hour|unit|day|item|month|year|week|night|person|kg|km|minute|page|seat|piece|copy|order|student|credit)\b" +
            @"|\bmultiply(?:ing)?\s+(?:it\s+|them\s+)?(?:by\s+)?(\d[\d,]*(?:\.\d+)?)|\bmultiply(?:ing)?\s+[^.;]{1,50}?\bby\s+(\d[\d,]*(?:\.\d+)?)|[*×]\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase))
        {
            var g = m.Groups.Cast<Group>().Skip(1).First(x => x.Success).Value;
            decimal v; if (!decimal.TryParse(g.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out v)) continue;
            if (!nums.Contains(v)) bad.Add("the number " + g.Replace(",", "") + " from the question is not used");
        }
        // "contains 'X'" is a pattern match, not an equality
        foreach (Match m in Regex.Matches(q, @"\b(?:contains?|containing|includes?)\b([^.;]*)", RegexOptions.IgnoreCase))
            foreach (Match v in Regex.Matches(m.Groups[1].Value, @"['‘]([^'’]{2,40})['’]"))
                if (sql.IndexOf("%" + v.Groups[1].Value, StringComparison.OrdinalIgnoreCase) < 0 && !Regex.IsMatch(sql, @"\b(LOCATE|INSTR|REGEXP|RLIKE)\b", RegexOptions.IgnoreCase))
                    bad.Add("'contains " + v.Groups[1].Value + "' needs LIKE '%" + v.Groups[1].Value + "%'");
        foreach (Match m in Regex.Matches(q, @"\(([A-Za-z]\w*_\w+)\)"))
            if (!Db.Tables.Any(t => t.Cols.Any(x => x.Name.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase))) && !has(m.Groups[1].Value))
                bad.Add("the name " + m.Groups[1].Value + " requested in the question is missing");
        // a column given in brackets, like "Customer City (City)", keeps its own name
        foreach (Match m in Regex.Matches(q, @"\(([A-Za-z]\w*)\)"))
        {
            string c = m.Groups[1].Value;
            if (!Db.Tables.Any(t => t.Cols.Any(x => x.Name.Equals(c, StringComparison.OrdinalIgnoreCase)))) continue;
            var al = Regex.Match(sql, @"(?<![\w(])(?:\w+\.)?" + Regex.Escape(c) + @"\s+AS\s+(\w+)", RegexOptions.IgnoreCase);
            if (al.Success && !al.Groups[1].Value.Equals(c, StringComparison.OrdinalIgnoreCase)) bad.Add("keep the column name " + c + " as it is, without the alias " + al.Groups[1].Value);
        }
        // AND mixed with OR at the same bracket level
        string flat = Regex.Replace(noStr, @"--[^\n]*|/\*.*?\*/", " ", RegexOptions.Singleline);
        flat = Regex.Replace(flat, @"\bBETWEEN\s+(\([^()]*\)|[^\s()]+)\s+AND\b", "BETWEEN $1 ", RegexOptions.IgnoreCase);
        var lv = new Stack<int>(); lv.Push(0);
        foreach (Match m in Regex.Matches(flat, @"[(),;]|\b(AND|OR|SELECT|FROM|WHERE|HAVING|ON|WHEN|THEN|ELSE|ELSEIF|IF|SET|ORDER|GROUP|LIMIT|JOIN|END|UNION|VALUES|RETURN)\b", RegexOptions.IgnoreCase))
        {
            string t = m.Value.ToUpperInvariant();
            if (t == "(") { lv.Push(0); continue; }
            if (t == ")") { if (lv.Count > 1) lv.Pop(); continue; }
            int f = lv.Pop(); f = t == "AND" ? f | 1 : t == "OR" ? f | 2 : 0; lv.Push(f);
            if (f == 3) { bad.Add("AND and OR are mixed without brackets: put brackets around the OR alternatives"); break; }
        }
        if (Regex.IsMatch(q, @"derived table|subquery in the FROM|inline view", RegexOptions.IgnoreCase) && !Regex.IsMatch(noStr, @"\b(FROM|JOIN)\s*\(\s*SELECT\b", RegexOptions.IgnoreCase))
            bad.Add("the question asks for a derived table: FROM (SELECT ...) AS name, not WITH");
        // "Test it by/with/for ...": the test statements must follow the definition
        if (Regex.IsMatch(q, @"\b(test|demonstrate|verify) (it|this|the (trigger|procedure|function))\b", RegexOptions.IgnoreCase)
            && Regex.IsMatch(sql, @"\bCREATE\s+(OR\s+REPLACE\s+)?(PROCEDURE|FUNCTION|TRIGGER)\b", RegexOptions.IgnoreCase))
        {
            int cr = Regex.Match(noStr, @"\bCREATE\s+(OR\s+REPLACE\s+)?(PROCEDURE|FUNCTION|TRIGGER)\b", RegexOptions.IgnoreCase).Index;
            var dm = Regex.Matches(noStr, @"^\s*DELIMITER\s*;\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline).Cast<Match>().Where(x => x.Index > cr).ToList();
            string tail = dm.Count > 0 ? noStr.Substring(dm[0].Index + dm[0].Length) : "";
            if (dm.Count == 0) { var cm = Regex.Match(noStr, @"\bCREATE\s+(OR\s+REPLACE\s+)?TRIGGER\b[^;]*;", RegexOptions.IgnoreCase); if (cm.Success) tail = noStr.Substring(cm.Index + cm.Length); }
            if (!Regex.IsMatch(tail, @"\b(CALL|UPDATE|INSERT|DELETE|SELECT)\b", RegexOptions.IgnoreCase)) bad.Add("the question asks to test it: add the test statements after the definition");
            else if (Regex.IsMatch(sql, @"\bOUT\s+\w+", RegexOptions.IgnoreCase) && Regex.IsMatch(tail, @"\bCALL\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(tail, @"\bSELECT\s+@", RegexOptions.IgnoreCase))
                bad.Add("after the CALL, SELECT the @ variables to show the OUT values");
        }
        return bad.Distinct().Take(4).ToList();
    }

    // ---- repairs that need no model: applied when a check fails, kept only if the result is better

    // the same text with strings and comments blanked out, so positions still match
    static string Mask(string sql)
    {
        return Regex.Replace(sql, @"'(?:[^'\\]|\\.|'')*'|--[^\n]*|/\*.*?\*/", m => m.Value[0] == '\'' ? "'" + new string('x', m.Length - 2) + "'" : new string(' ', m.Length), RegexOptions.Singleline);
    }
    static int Close(string mask, int open)   // index of the bracket that closes mask[open]
    {
        for (int i = open, d = 0; i < mask.Length; i++) { if (mask[i] == '(') d++; else if (mask[i] == ')' && --d == 0) return i; }
        return -1;
    }
    // WHERE a AND b OR c OR d AND e  ->  WHERE a AND (b OR c OR d) AND e
    static string BracketOrs(string sql)
    {
        string mask = Mask(sql);
        var toks = Regex.Matches(mask, @"[();]|\b(WHERE|HAVING|AND|OR|BETWEEN|CASE|GROUP|ORDER|LIMIT|UNION|WINDOW)\b", RegexOptions.IgnoreCase).Cast<Match>().ToList();
        var ins = new List<KeyValuePair<int, string>>();
        for (int k = 0; k < toks.Count; k++)
        {
            string t = toks[k].Value.ToUpperInvariant(); if (t != "WHERE" && t != "HAVING") continue;
            int depth = 0, start = toks[k].Index + toks[k].Length, end = mask.Length; bool betw = false, skip = false; var conn = new List<Match>();
            for (int j = k + 1; j < toks.Count; j++)
            {
                var m = toks[j]; string u = m.Value.ToUpperInvariant();
                if (u == "(") { depth++; continue; }
                if (u == ")") { if (depth == 0) { end = m.Index; break; } depth--; continue; }
                if (depth > 0) continue;
                if (u == "CASE") { skip = true; continue; }
                if (u == "BETWEEN") { betw = true; continue; }
                if (u == "AND" && betw) { betw = false; continue; }
                if (u == "AND" || u == "OR") { conn.Add(m); continue; }
                end = m.Index; break;
            }
            if (skip || !conn.Any(c => c.Value.Equals("OR", StringComparison.OrdinalIgnoreCase)) || !conn.Any(c => c.Value.Equals("AND", StringComparison.OrdinalIgnoreCase))) continue;
            var s = new List<int> { start }; var e = new List<int>();
            foreach (var c in conn) { e.Add(c.Index); s.Add(c.Index + c.Length); }
            e.Add(end);
            for (int a = 0; a < conn.Count; a++)
            {
                if (!conn[a].Value.Equals("OR", StringComparison.OrdinalIgnoreCase) || (a > 0 && conn[a - 1].Value.Equals("OR", StringComparison.OrdinalIgnoreCase))) continue;
                int b = a; while (b + 1 < conn.Count && conn[b + 1].Value.Equals("OR", StringComparison.OrdinalIgnoreCase)) b++;
                int p = s[a]; while (p < mask.Length && char.IsWhiteSpace(mask[p])) p++;
                int q = e[b + 1]; while (q > p && char.IsWhiteSpace(mask[q - 1])) q--;
                ins.Add(new KeyValuePair<int, string>(p, "(")); ins.Add(new KeyValuePair<int, string>(q, ")"));
            }
        }
        foreach (var x in ins.OrderByDescending(x => x.Key)) sql = sql.Insert(x.Key, x.Value);
        return sql;
    }
    // WITH d AS (SELECT ...) SELECT ... FROM d  ->  SELECT ... FROM (SELECT ...) AS d
    static string InlineCte(string sql)
    {
        sql = Regex.Replace(sql, @"^\s*--[^\n]*\n", "", RegexOptions.Multiline).Trim();
        var m = Regex.Match(sql, @"^WITH\s+(\w+)\s+AS\s*\(", RegexOptions.IgnoreCase);
        if (!m.Success) return sql;
        string mask = Mask(sql); int close = Close(mask, m.Index + m.Length - 1);
        if (close < 0 || Regex.IsMatch(sql.Substring(close + 1), @"^\s*,")) return sql;
        string name = m.Groups[1].Value, body = sql.Substring(m.Index + m.Length, close - m.Index - m.Length).Trim(), rest = sql.Substring(close + 1).Trim();
        return Regex.Replace(rest, @"\b(FROM|JOIN)\s+" + Regex.Escape(name) + @"\b(?:\s+(?:AS\s+)?(?!(?:ON|WHERE|JOIN|GROUP|ORDER|LEFT|RIGHT|INNER|CROSS|NATURAL|LIMIT|HAVING|USING)\b)(\w+))?",
            x => x.Groups[1].Value + " (" + body + ") AS " + (x.Groups[2].Success ? x.Groups[2].Value : name), RegexOptions.IgnoreCase);
    }
    // (SELECT AVG(x) FROM t) AS Overall ... a - Overall  ->  a - (SELECT AVG(x) FROM t)
    static string ExpandAlias(string sql, string alias)
    {
        string mask = Mask(sql);
        var d = Regex.Match(mask, @"\)\s+AS\s+" + Regex.Escape(alias) + @"\b", RegexOptions.IgnoreCase);
        if (!d.Success) return sql;
        int open = -1;
        for (int i = d.Index, depth = 0; i >= 0; i--) { if (mask[i] == ')') depth++; else if (mask[i] == '(' && --depth == 0) { open = i; break; } }
        if (open < 0) return sql;
        string expr = sql.Substring(open, d.Index - open + 1);
        if (!Regex.IsMatch(expr, @"^\(\s*SELECT\b", RegexOptions.IgnoreCase)) return sql;
        return Regex.Replace(sql, @"(?<![\w.@])(AS\s+)?" + Regex.Escape(alias) + @"(?!\w)", x => x.Groups[1].Success || x.Index < d.Index ? x.Value : expr, RegexOptions.IgnoreCase);
    }
    // AVG(col) in the outer query, where no table of that query has col  ->  (SELECT AVG(col) FROM owner)
    string ScalarAggregate(string sql, string col)
    {
        var owners = Db.Tables.Where(t => !t.IsView && t.Cols.Any(c => c.Name.Equals(col, StringComparison.OrdinalIgnoreCase))).ToList();
        if (owners.Count != 1) return sql;
        string real = owners[0].Cols.First(c => c.Name.Equals(col, StringComparison.OrdinalIgnoreCase)).Name, mask = Mask(sql);
        var hits = Regex.Matches(mask, @"\b(AVG|SUM|MIN|MAX)\s*\(\s*" + Regex.Escape(col) + @"\s*\)", RegexOptions.IgnoreCase).Cast<Match>().ToList();
        var outer = new List<Match>();
        foreach (var m in hits)
        {   // skip calls that sit inside a subquery
            var open = new Stack<bool>();
            for (int i = 0; i < m.Index; i++)
                if (mask[i] == '(') open.Push(Regex.IsMatch(mask.Substring(i + 1, Math.Min(12, mask.Length - i - 1)), @"^\s*SELECT\b", RegexOptions.IgnoreCase));
                else if (mask[i] == ')' && open.Count > 0) open.Pop();
            if (!open.Contains(true)) outer.Add(m);
        }
        foreach (var m in outer.OrderByDescending(x => x.Index))
            sql = sql.Substring(0, m.Index) + "(SELECT " + m.Groups[1].Value.ToUpperInvariant() + "(" + real + ") FROM " + owners[0].Name + ")" + sql.Substring(m.Index + m.Length);
        return sql;
    }
    // job_role IN ('A', 'B') when the question says "contains 'A', 'B'"  ->  (job_role LIKE '%A%' OR job_role LIKE '%B%')
    static string ContainsToLike(string sql, List<string> vals)
    {
        var set = new HashSet<string>(vals, StringComparer.OrdinalIgnoreCase);
        sql = Regex.Replace(sql, @"([\w.]+)\s+IN\s*\(\s*('[^']*'(?:\s*,\s*'[^']*')*)\s*\)", m =>
        {
            var v = Regex.Matches(m.Groups[2].Value, @"'([^']*)'").Cast<Match>().Select(x => x.Groups[1].Value).ToList();
            return v.All(set.Contains) ? "(" + string.Join(" OR ", v.Select(x => m.Groups[1].Value + " LIKE '%" + x + "%'")) + ")" : m.Value;
        }, RegexOptions.IgnoreCase);
        foreach (var v in vals) sql = Regex.Replace(sql, @"([\w.]+)\s*=\s*'" + Regex.Escape(v) + "'", "$1 LIKE '%" + v.Replace("$", "$$") + "%'", RegexOptions.IgnoreCase);
        return sql;
    }
    string AutoFix(string sql, List<string> lint, string err)
    {
        string f = sql;
        var uc = Regex.Match(err ?? "", @"Unknown column '([^'.]+)'");
        if (uc.Success) { f = ExpandAlias(f, uc.Groups[1].Value); f = ScalarAggregate(f, uc.Groups[1].Value); }
        var like = lint.Select(l => Regex.Match(l, @"^'contains (.+)' needs LIKE")).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        if (like.Count > 0) f = ContainsToLike(f, like);
        foreach (var l in lint)
        {
            var k = Regex.Match(l, @"^keep the column name (\w+) as it is, without the alias (\w+)");
            if (k.Success) f = Regex.Replace(f, @"(?<![\w(])((?:\w+\.)?" + Regex.Escape(k.Groups[1].Value) + @")\s+AS\s+" + Regex.Escape(k.Groups[2].Value) + @"\b", "$1", RegexOptions.IgnoreCase);
            if (l.StartsWith("AND and OR are mixed")) f = BracketOrs(f);
            if (l.StartsWith("the question asks for a derived table")) f = InlineCte(f);
        }
        return f;
    }

    // short reminders added under the question for patterns a small model often gets wrong
    string Tips(string q)
    {
        var t = new List<string>();
        if (Regex.IsMatch(q, @"\b(contains?|containing)\s+['‘]", RegexOptions.IgnoreCase))
            t.Add("'contains X' is col LIKE '%X%'. Several alternatives go in brackets: AND (col LIKE '%X%' OR col LIKE '%Y%').");
        if (Regex.IsMatch(q, @"\bper (hour|unit|day|item|night|person)\b|\bmultiply", RegexOptions.IgnoreCase))
            t.Add("Use the rate or multiplier from the question exactly as written.");
        if (Regex.IsMatch(q, @"derived table|subquery in the FROM", RegexOptions.IgnoreCase))
            t.Add("Write the derived table inside FROM: FROM (SELECT ... GROUP BY ...) AS da JOIN ... ON ... Do not use WITH.");
        if (Regex.IsMatch(q, @"company[- ]wide|overall|whole company|entire|all employees", RegexOptions.IgnoreCase) && Regex.IsMatch(q, @"average|total|sum|maximum|minimum", RegexOptions.IgnoreCase))
            t.Add("An overall value is a scalar subquery such as (SELECT AVG(col) FROM table). Write it again wherever it is needed; never put AVG/SUM directly in WHERE.");
        if (Regex.IsMatch(q, @"\btest (it|this)\b", RegexOptions.IgnoreCase) && Regex.IsMatch(q, @"\binsert", RegexOptions.IgnoreCase))
        {
            var tb = Db.Tables.FirstOrDefault(x => Regex.IsMatch(q, @"\bon (the )?`?" + Regex.Escape(x.Name) + @"\b", RegexOptions.IgnoreCase));
            if (tb != null) try
            {
                var row = Db.Rows("SELECT * FROM `" + tb.Name + "` LIMIT 1").FirstOrDefault();
                if (row != null && row.Length == tb.Cols.Count)
                {
                    var vals = tb.Cols.Select((c, i) => row[i] == "NULL" || Regex.IsMatch(c.Type, @"^(INT|BIGINT|SMALLINT|TINYINT|DECIMAL|FLOAT|DOUBLE|NUMERIC)", RegexOptions.IgnoreCase) ? row[i] : "'" + row[i].Replace("'", "''") + "'");
                    string tip = "A valid row of " + tb.Name + " is: INSERT INTO " + tb.Name + " (" + string.Join(", ", tb.Cols.Select(c => c.Name)) + ") VALUES (" + string.Join(", ", vals) + ");";
                    var pk = tb.Cols.FirstOrDefault(c => c.Pk && Regex.IsMatch(c.Type, "INT", RegexOptions.IgnoreCase));
                    if (pk != null) { var n = Db.Rows("SELECT MAX(`" + pk.Name + "`) + 1 FROM `" + tb.Name + "`").FirstOrDefault(); if (n != null) tip += " Give " + pk.Name + " a new value such as " + n[0] + " and change only what the test needs."; }
                    t.Add(tip);
                }
            }
            catch { }
        }
        if (Regex.IsMatch(q, @"\b(test|demonstrate) (it|this)\b", RegexOptions.IgnoreCase))
            t.Add("After DELIMITER ; write every test statement the question asks for (for OUT parameters: CALL p(1, @a, @b); SELECT @a, @b;). A test that must fail is expected to raise the error.");
        return t.Count == 0 ? "" : "\nNotes:\n- " + string.Join("\n- ", t);
    }

    void Restore()
    {
        Db.Reset();
        foreach (var k in kept) Db.Run(k);
    }

    // The manuals also use tables like "employee". If the user's table of that name has other columns,
    // rename it inside the example so the model does not copy columns that do not exist.
    bool Fits(string sql)
    {
        var known = new HashSet<string>(Db.Tables.SelectMany(t => t.Cols.Select(c => c.Name).Concat(new[] { t.Name })), StringComparer.OrdinalIgnoreCase);
        var alias = new HashSet<string>(Regex.Matches(sql, @"\bAS\s+(\w+)", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups[1].Value), StringComparer.OrdinalIgnoreCase);
        return Regex.Matches(Regex.Replace(sql, "'[^']*'", ""), @"\b([A-Za-z]+_[A-Za-z]+|Fname|Lname|Dname|Dno|Essn|Salary|Pno|Ssn)\b").Cast<Match>().All(m => known.Contains(m.Value) || alias.Contains(m.Value));
    }
    string Disguise(string sql)
    {
        if (Fits(sql)) return sql;
        foreach (var t in Db.Tables) sql = Regex.Replace(sql, @"(?<![\w.'])" + Regex.Escape(t.Name) + @"(?![\w'])", "sample_" + t.Name.ToLower(), RegexOptions.IgnoreCase);
        return sql;
    }

    static string Key(string output)   // result rows only, without headers, timing or order
    {
        var l = output.Replace("\r", "").Split('\n').Where(x => x.StartsWith("|")).Select(x => Regex.Replace(x, @"\s+", " ")).ToList();
        return string.Join("\n", l.Skip(1).OrderBy(x => x, StringComparer.Ordinal));
    }

    static string ErrText(string e)
    {
        e = Regex.Replace(e, @"^ERROR (\d+) \((\w+)\) at line \d+( in file: '[^']*')?:", "ERROR $1:", RegexOptions.Multiline).Trim();
        return e.Length > 400 ? e.Substring(0, 400) : e;
    }

    public Answer Ask(string q, Action<string> status, Action<string> stream)
    {
        var sw = Stopwatch.StartNew(); var a = new Answer { Question = q };
        Llm.Cancel = false;
        string sys = System(q);
        if (IsConcept(q))
        {
            a.IsText = true;
            status("Writing the explanation...");
            string p = "<|im_start|>system\nYou are a teaching assistant for a university MySQL database lab. Answer clearly and briefly (under 150 words), with a short MySQL example when useful.<|im_end|>\n<|im_start|>user\n" + q + "<|im_end|>\n<|im_start|>assistant\n";
            a.Text = Llm.Complete(p, 400, 0, new[] { "<|im_end|>" }, stream).Trim(); a.Ok = true; a.Seconds = sw.Elapsed.TotalSeconds; return a;
        }
        int nEx; if (!int.TryParse(Environment.GetEnvironmentVariable("T2S_EX"), out nEx)) nEx = 3;
        var ex = Know.Best(q, nEx, Fits);
        if (IsAdvanced(q))
        {   // the closest harder example replaces the weakest lab example and goes last, nearest the question
            var adv = Advanced.Best(q, 1, Fits);
            if (adv.Count > 0) { if (ex.Count >= nEx && ex.Count > 0) ex.RemoveAt(0); ex.Add(adv[0]); }
        }
        var sb = new StringBuilder();
        string tips = Tips(q);
        string plain = "Answer this question using only the schema above:\n" + q + tips;
        if (ex.Count > 0)
        {
            sb.Append("Examples from the lab manual. They use a DIFFERENT database, so copy only the technique:\n");
            foreach (var e in ex) sb.Append("Q: " + e.Q + "\n" + Disguise(e.Sql) + "\n\n");
        }
        sb.Append("Now answer this question using only the schema above:\n" + q + tips);
        string prompt = sys + "<|im_start|>user\n" + sb + "<|im_end|>\n<|im_start|>assistant\n```sql\n";

        int bestScore = int.MaxValue; string hints = ""; bool leaked = false;
        for (int i = 0; i < 3; i++)
        {
            a.Tries = i + 1;
            status(i == 0 ? "Writing SQL..." : "Fixing SQL (try " + (i + 1) + ")...");
            if (i > 0 && stream != null) stream("\n\n-- correcting:\n");
            string sql = Clean(Llm.Complete(prompt, 600, i == 2 ? 0.5 : 0, new[] { "```", "<|im_end|>" }, stream));
            if (sql == "" ) { prompt += " "; continue; }
            status("Checking SQL on a copy of the database...");
            bool ro = Sandbox.IsReadOnly(sql);
            var r = Db.Run(sql);
            string err = r.Ok ? "" : ErrText(r.Error);
            if (r.Ok && ro && Regex.IsMatch(sql, "GROUP\\s+BY", RegexOptions.IgnoreCase)) { var s2 = Db.RunStrict(sql); if (!s2.Ok && s2.Error.Contains("GROUP BY") && !s2.Error.Contains("timeout")) err = ""; if (!s2.Ok && Regex.IsMatch(s2.Error, "1055")) a.Notes.Add("strict"); }
            var lint = Lint(q, sql);
            int score = (r.Ok ? 0 : 100) + lint.Count;
            string fx = AutoFix(sql, lint, err);
            if (fx != sql)
            {   // a repair that needs no model; keep it only if it scores better
                if (!ro) Restore();
                var r2 = Db.Run(fx); var l2 = Lint(q, fx); int s2 = (r2.Ok ? 0 : 100) + l2.Count;
                if (s2 < score) { sql = fx; r = r2; lint = l2; score = s2; err = r2.Ok ? "" : ErrText(r2.Error); }
            }
            string log = Environment.GetEnvironmentVariable("T2S_LOG");   // optional trace of every try, for testing
            if (!string.IsNullOrEmpty(log)) try { File.AppendAllText(log, "=== try " + (i + 1) + ": " + q + "\n" + string.Join("\n", ex.Select(e => "[example] " + e.Q)) + "\n" + sql + "\n[error] " + err + "\n[checks] " + string.Join("; ", lint) + "\n\n"); } catch { }
            if (!ro) { if (r.Ok && lint.Count == 0 && KeepChanges) kept.Add(sql); else Restore(); }
            if (score < bestScore)
            {
                bestScore = score; a.Sql = sql; a.Output = r.Output; a.Error = err; a.Ok = r.Ok;
                a.Notes = lint.ToList();
            }
            if (score == 0)
            {   // second opinion: same question without examples; if the two results differ, a third answer decides
                if (ro && a.Tries < 3 && Environment.GetEnvironmentVariable("T2S_VOTE") != "0")
                {
                    status("Double-checking the answer...");
                    var votes = new List<string[]> { new[] { sql, Key(r.Output) } };
                    string basePrompt = sys + "<|im_start|>user\n" + plain + "<|im_end|>\n<|im_start|>assistant\n```sql\n";
                    for (int v = 0; v < 2; v++)
                    {
                        string alt = Clean(Llm.Complete(v == 0 ? basePrompt : prompt, 600, v == 0 ? 0 : 0.6, new[] { "```", "<|im_end|>" }, null));
                        if (alt == "" || !Sandbox.IsReadOnly(alt)) continue;
                        if (Regex.Replace(alt, @"\s+", " ").Equals(Regex.Replace(sql, @"\s+", " "), StringComparison.OrdinalIgnoreCase)) { votes.Add(new[] { sql, votes[0][1] }); break; }
                        var ar = Db.Run(alt); var al = Lint(q, alt);
                        if (!string.IsNullOrEmpty(log)) try { File.AppendAllText(log, "--- vote " + (v + 1) + "\n" + alt + "\n[error] " + (ar.Ok ? "" : ErrText(ar.Error)) + "\n[checks] " + string.Join("; ", al) + "\n\n"); } catch { }
                        if (!ar.Ok || al.Count > 0) continue;
                        votes.Add(new[] { alt, Key(ar.Output) });
                        if (votes.Last()[1] == votes[0][1]) break;
                        if (votes.Count == 3 && votes[1][1] == votes[2][1]) { a.Sql = votes[1][0]; a.Output = Db.Run(a.Sql).Output; }
                    }
                    if (votes.Count > 1 && votes.GroupBy(x => x[1]).All(x => x.Count() == 1))
                        a.Notes.Add("two drafts gave different results; the other draft was:\n" + votes[1][0]);
                }
                break;
            }
            string fb = !r.Ok ? "MariaDB rejected it: " + err + "\n" : "";
            if (lint.Count > 0) fb += "Check again: " + string.Join("; ", lint) + ".\n";
            var uc = Regex.Match(err, @"Unknown column '(?:[^'.]*\.)*([^'.]+)'");
            if (uc.Success)
            {
                var own = Db.Tables.Where(t => t.Cols.Any(c => c.Name.Equals(uc.Groups[1].Value, StringComparison.OrdinalIgnoreCase))).Select(t => t.Name).ToList();
                fb += own.Count > 0 ? "Column " + uc.Groups[1].Value + " exists only in: " + string.Join(", ", own.Take(5)) + ".\n" : "No table has a column " + uc.Groups[1].Value + ".\n";
            }
            if (err.Contains("1093")) fb += "Wrap the subquery in a derived table: (SELECT x FROM (SELECT ...) AS t).\n";
            var fk = Regex.Match(err, @"FOREIGN KEY \(`(\w+)`\) REFERENCES `(\w+)` \(`(\w+)`\)");
            if (fk.Success) { var ok = Db.Rows("SELECT `" + fk.Groups[3].Value + "` FROM `" + fk.Groups[2].Value + "` LIMIT 3").Select(x => x[0]); fb += fk.Groups[1].Value + " must be an existing " + fk.Groups[2].Value + "." + fk.Groups[3].Value + ", such as " + string.Join(", ", ok) + ".\n"; }
            var nd = Regex.Match(err, @"Field '(\w+)' doesn't have a default value");
            if (nd.Success) fb += "Give " + nd.Groups[1].Value + " a value in the INSERT.\n";
            if (err.Contains("1062")) fb += "That key already exists: use a new key value.\n";
            if (err.Contains("1111")) fb += "An aggregate cannot be in WHERE: use HAVING, or compare with a scalar subquery (SELECT AVG(col) FROM t).\n";
            if (err.Contains("1064") && Regex.IsMatch(sql, @"\b(PROCEDURE|TRIGGER|FUNCTION)\b", RegexOptions.IgnoreCase)) fb += "Write DELIMITER $$ before CREATE, end the body with END $$, then DELIMITER ; and the test statements.\n";
            hints += fb;
            bool names = Regex.IsMatch(err, "Unknown column|doesn't exist|Unknown table");
            if (names) foreach (var t in Db.Tables.Where(t => Regex.IsMatch(sql, @"\b" + Regex.Escape(t.Name) + @"\b", RegexOptions.IgnoreCase)).Take(4))
                hints += "Table " + t.Name + " has only: " + string.Join(", ", t.Cols.Select(c => c.Name)) + ".\n";
            leaked |= names;
            var alone = lint.Select(x => Regex.Match(x, @"^use only the table (\w+)")).FirstOrDefault(x => x.Success);
            var lone = alone == null ? null : Db.Tables.First(t => t.Name.Equals(alone.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
            if (lone != null) prompt = System(q, Sandbox.One(lone, true)) + "<|im_start|>user\n" + plain + "<|im_end|>\n<|im_start|>assistant\n```sql\n";   // show only that table
            else if (leaked) prompt = sys + "<|im_start|>user\n" + plain + "\nImportant:\n" + hints + "<|im_end|>\n<|im_start|>assistant\n```sql\n";   // without the examples
            else if (i == 1) prompt = sys + "<|im_start|>user\n" + sb + "\nImportant:\n" + hints + "<|im_end|>\n<|im_start|>assistant\n```sql\n";   // fresh start, not anchored on the wrong SQL
            else prompt += sql + "\n```<|im_end|>\n<|im_start|>user\n" + fb + "Write the corrected full SQL.<|im_end|>\n<|im_start|>assistant\n```sql\n";
        }
        if (a.Ok && KeepChanges && !Sandbox.IsReadOnly(a.Sql)) { if (!kept.Contains(a.Sql)) { kept.Add(a.Sql); Restore(); } Db.ReadSchema(); }
        a.Seconds = sw.Elapsed.TotalSeconds;
        return a;
    }

    // "1. ... 2. ..." pasted from a PDF becomes separate questions; wrapped lines are rejoined.
    public static List<string> Split(string text)
    {
        var res = new List<string>(); StringBuilder cur = null;
        var lines = text.Replace("\r", "").Split('\n');
        bool numbered = lines.Count(l => Regex.IsMatch(l, @"^\s*(Q(uestion)?\s*)?\d{1,2}\s*[\.\):]\s+\S", RegexOptions.IgnoreCase)) > 0;
        foreach (var l in lines)
        {
            var m = Regex.Match(l, @"^\s*(?:Q(?:uestion)?\s*)?\d{1,2}\s*[\.\):]\s+(.*)$", RegexOptions.IgnoreCase);
            if (numbered && m.Success) { if (cur != null) res.Add(cur.ToString()); cur = new StringBuilder(m.Groups[1].Value.Trim()); }
            else if (l.Trim() == "" && !numbered) { if (cur != null) { res.Add(cur.ToString()); cur = null; } }
            else { if (cur == null) cur = new StringBuilder(); if (cur.Length > 0) cur.Append(' '); cur.Append(l.Trim()); }
        }
        if (cur != null) res.Add(cur.ToString());
        return res.Select(x => x.Trim()).Where(x => x.Length > 2).ToList();
    }
    // ---- scenario text -> new database, no file needed
    const string DesignRules =
        "You are a relational database designer for a university MySQL lab. Turn the scenario into CREATE TABLE statements for MySQL.\n" +
        "Rules:\n" +
        "- One table for each entity in the scenario, and no extra tables. Use the table and column names given in the scenario exactly, with singular table names.\n" +
        "- Include every attribute the scenario mentions and do not invent others.\n" +
        "- Every table has a PRIMARY KEY. IDs are INT. Names are VARCHAR(100), phone numbers, ISBN, card and code numbers VARCHAR(20), dates DATE, money DECIMAL(10,2).\n" +
        "- One-to-one ('at most one'): the foreign key column is also UNIQUE.\n" +
        "- One-to-many (A has, offers, keeps or places several B): table B holds the foreign key to A. Check every sentence for such a link. Many-to-many: a junction table holds both foreign keys.\n" +
        "- A junction table that records events over time has a composite PRIMARY KEY of both foreign keys plus the date and the type.\n" +
        "- Declare every link as FOREIGN KEY (col) REFERENCES Parent(col). Foreign key columns and names are NOT NULL.\n" +
        "- Only list fixed values with ENUM when the scenario gives all of them; 'e.g.' values use VARCHAR.\n" +
        "- Create parent tables first. No INSERT, no USE, no comments, no explanations.\n";
    const string DesignExample =
        "Scenario: A school tracks Teachers (Teacher_ID, Name) and Courses (Course_ID, Title, and the Teacher_ID who teaches it). Students have Student_ID and Full_Name. " +
        "A student can take many courses and a course has many students; an Attendance table records the student, the course, the exact Class_Date and the Status.";
    const string DesignAnswer =
        "CREATE TABLE Teacher (\n  Teacher_ID INT PRIMARY KEY,\n  Name VARCHAR(100) NOT NULL\n);\n\n" +
        "CREATE TABLE Course (\n  Course_ID INT PRIMARY KEY,\n  Title VARCHAR(100) NOT NULL,\n  Teacher_ID INT NOT NULL,\n  FOREIGN KEY (Teacher_ID) REFERENCES Teacher(Teacher_ID)\n);\n\n" +
        "CREATE TABLE Student (\n  Student_ID INT PRIMARY KEY,\n  Full_Name VARCHAR(100) NOT NULL\n);\n\n" +
        "CREATE TABLE Attendance (\n  Student_ID INT NOT NULL,\n  Course_ID INT NOT NULL,\n  Class_Date DATE NOT NULL,\n  Status VARCHAR(20) NOT NULL,\n  PRIMARY KEY (Student_ID, Course_ID, Class_Date, Status),\n" +
        "  FOREIGN KEY (Student_ID) REFERENCES Student(Student_ID),\n  FOREIGN KEY (Course_ID) REFERENCES Course(Course_ID)\n);";

    public static bool IsDesign(string q)
    {
        return q.Length > 120 && Regex.IsMatch(q, @"\bdatabase design\b|\bscenario\s*:|\bdesign (a|an|the) (\w+ )?(database|schema)\b|\bneeds? (a|to build a|to design a) (relational )?database\b", RegexOptions.IgnoreCase);
    }

    // Keeps only table definitions and puts every parent before its children.
    static string DesignScript(string raw)
    {
        int fence = raw.IndexOf("```", StringComparison.Ordinal); if (fence >= 0) raw = raw.Substring(0, fence);
        raw = Regex.Replace(raw, @"--[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);
        var st = raw.Split(';').Select(x => x.Trim()).Where(x => Regex.IsMatch(x, @"^(CREATE\s+TABLE|ALTER\s+TABLE)\b", RegexOptions.IgnoreCase)).ToList();
        var make = st.Where(x => Regex.IsMatch(x, @"^CREATE", RegexOptions.IgnoreCase)).ToList();
        Func<string, string> name = x => Regex.Match(x, @"^CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?[`""]?(\w+)", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
        var all = new HashSet<string>(make.Select(name)); var done = new HashSet<string>(); var res = new List<string>();
        while (make.Count > 0)
        {
            var next = make.FirstOrDefault(x => Regex.Matches(x, @"REFERENCES\s+[`""]?(\w+)", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups[1].Value.ToLowerInvariant())
                .All(p => p == name(x) || done.Contains(p) || !all.Contains(p))) ?? make[0];
            make.Remove(next); done.Add(name(next)); res.Add(next);
        }
        res.AddRange(st.Where(x => Regex.IsMatch(x, @"^ALTER", RegexOptions.IgnoreCase)));
        var sql = string.Join("\n\n", res.Select(x => x + ";"));
        // table names that are reserved words, such as Order, need backticks
        return Regex.Replace(sql, @"(\b(?:CREATE\s+TABLE(?:\s+IF\s+NOT\s+EXISTS)?|ALTER\s+TABLE|REFERENCES)\s+)(Order|Group|Table|Key|Index|Condition|Rank|Range|Rows|Select|Check|Column|Grant|Schema|Use|Usage|Match|Release|Return|Leave|Load|Call|Case|Change|Option|References|Trigger)(?=\s*\(|\s)", "$1`$2`", RegexOptions.IgnoreCase);
    }

    List<string> DesignLint(string q)
    {
        var bad = new List<string>();
        var names = new HashSet<string>(Db.Tables.Select(t => t.Name).Concat(Db.Tables.SelectMany(t => t.Cols).Select(c => c.Name)), StringComparer.OrdinalIgnoreCase);
        foreach (var w in Regex.Matches(q, @"\b[A-Za-z]+(?:_[A-Za-z]+)+\b").Cast<Match>().Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!names.Contains(w)) bad.Add(w + " from the scenario is missing");
        if (Regex.IsMatch(q, @"\bat most one\b", RegexOptions.IgnoreCase) && !Db.Tables.Any(t => t.Cols.Any(c => c.Uni && c.Ref != null) || (t.Cols.Count(c => c.Pk) == 1 && t.Cols.Any(c => c.Pk && c.Ref != null))))
            bad.Add("the 'at most one' link needs UNIQUE on its foreign key column");
        foreach (var t in Db.Tables)
        {
            foreach (var c in t.Cols.Where(c => Regex.IsMatch(c.Name, "isbn|phone|mobile", RegexOptions.IgnoreCase) && Regex.IsMatch(c.Type, "INT", RegexOptions.IgnoreCase))) bad.Add(c.Name + " in " + t.Name + " must be VARCHAR(20), not INT");
            var pk = t.Cols.Where(c => c.Pk).ToList();
            if (pk.Count == 0) bad.Add("table " + t.Name + " has no PRIMARY KEY");
            foreach (var c in t.Cols.Where(c => c.Ref == null && c.RefGuess != null)) bad.Add("in " + t.Name + " declare FOREIGN KEY (" + c.Name + ") REFERENCES " + c.RefGuess.Replace(".", "(") + ")");
            if (pk.Count >= 2 && pk.All(c => c.Ref != null))
            {
                var d = t.Cols.FirstOrDefault(c => !c.Pk && c.Type.StartsWith("DATE"));
                if (d != null) bad.Add("the PRIMARY KEY of " + t.Name + " must also include " + d.Name + ", or the same pair could be stored only once");
            }
        }
        if (Db.Tables.Count > 1) foreach (var t in Db.Tables)
            if (!t.Cols.Any(c => c.Ref != null) && !Db.Tables.Any(o => o.Cols.Any(c => c.Ref != null && c.Ref.StartsWith(t.Name + ".", StringComparison.OrdinalIgnoreCase)))) bad.Add("table " + t.Name + " is not linked: the table that belongs to it (what it has, offers or places) needs its primary key as a FOREIGN KEY");
        return bad.Distinct().Take(8).ToList();
    }

    string Relations(string sql)
    {
        var shown = Regex.Matches(sql, @"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?[`""]?(\w+)", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups[1].Value).GroupBy(x => x.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        Func<string, string> N = x => shown.ContainsKey(x.ToLowerInvariant()) ? shown[x.ToLowerInvariant()] : x;   // keep the capitals of the script
        var sb = new StringBuilder();
        foreach (var t in Db.Tables)
        {
            var fks = t.Cols.Where(c => c.Ref != null).ToList(); bool single = t.Cols.Count(c => c.Pk) == 1;
            foreach (var c in fks) sb.Append(N(c.Ref.Split('.')[0]) + ((c.Pk && single) || c.Uni ? "  1 : 1  " : "  1 : many  ") + N(t.Name) + "   (" + N(t.Name) + "." + c.Name + " -> " + N(c.Ref.Split('.')[0]) + "." + c.Ref.Split('.')[1] + ")\n");
            var parents = fks.Where(c => c.Pk).Select(c => c.Ref.Split('.')[0]).Distinct().ToList();
            if (parents.Count == 2) sb.Append(N(parents[0]) + "  many : many  " + N(parents[1]) + "   (through " + N(t.Name) + ")\n");
        }
        return sb.Length == 0 ? "No relationships.\n" : sb.ToString();
    }

    public static string DesignFile { get { return Path.Combine(Paths.Work, "design.sql"); } }

    public Answer Design(string scenario, Action<string> status, Action<string> stream)
    {
        var sw = Stopwatch.StartNew(); var a = new Answer { Question = scenario };
        Llm.Cancel = false;
        if (scenario.Length > 6000) throw new Exception("The scenario is too long. Paste only the design part (up to about 900 words).");
        string head = "<|im_start|>system\n" + DesignRules + "<|im_end|>\n<|im_start|>user\n" + DesignExample + "<|im_end|>\n<|im_start|>assistant\n```sql\n" + DesignAnswer + "\n```<|im_end|>\n<|im_start|>user\n" + scenario;
        string tail = "<|im_end|>\n<|im_start|>assistant\n```sql\n"; string prompt = head + tail;
        string temp = Path.Combine(Paths.Work, "candidate.sql"); int best = int.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            a.Tries = i + 1;
            status(i == 0 ? "Designing the tables..." : "Improving the design (try " + (i + 1) + ")...");
            if (i > 0 && stream != null) stream("\n\n-- correcting:\n");
            string sql = DesignScript(Llm.Complete(prompt, 1200, i == 2 ? 0.4 : 0, new[] { "```", "<|im_end|>" }, stream));
            string err = ""; List<string> lint = new List<string>(); bool made = false;
            if (sql == "") err = "no CREATE TABLE statement was written";
            else
            {
                status("Creating the tables in the built-in database...");
                File.WriteAllText(temp, "SET FOREIGN_KEY_CHECKS=1;\n" + sql, new UTF8Encoding(false));   // strict: parents must exist first
                try { Open(temp); made = true; err = ErrText(Regex.Match(Db.LoadWarnings, @"ERROR[\s\S]*").Value); lint = DesignLint(scenario); }
                catch (OperationCanceledException) { throw; }
                catch (Exception x) { err = ErrText(x.Message); }
            }
            int score = (made ? 0 : 1000) + (err != "" ? 100 : 0) + lint.Count;
            if (sql != "" && score < best) { best = score; a.Sql = sql; a.Error = err; a.Ok = made && err == ""; a.Notes = lint; }
            if (score == 0) break;
            prompt = head + "\n\nA first attempt was:\n" + sql + "\n\nProblems to fix:\n" + (err != "" ? "- MariaDB said: " + err + "\n" : "") + string.Concat(lint.Select(l => "- " + l + "\n")) + "Write the full corrected design." + tail;
        }
        if (best < 1000)
        {
            File.WriteAllText(DesignFile, "SET FOREIGN_KEY_CHECKS=1;\n" + a.Sql, new UTF8Encoding(false));
            Open(DesignFile); a.Output = Relations(a.Sql);
        }
        a.Seconds = sw.Elapsed.TotalSeconds;
        return a;
    }

    public void Stop() { Llm.Stop(); Db.Stop(); }
}

// ------------------------------------------------------------------ window
// ---------- look and feel: two neutral themes, no accent colours ----------
class Theme
{
    public bool Dark;
    public Color Bg, Panel, Raise, Line, Text, Mute, Faint, Btn, BtnB, Inv, InvT, Sel, Kw, Str, Num, Com, Head, Alt, Warn, Err;
    static Color H(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
    public static Theme Make(bool dark)
    {
        return dark
            ? new Theme { Dark = true, Bg = H(0x141619), Panel = H(0x1a1c20), Raise = H(0x202328), Line = H(0x2b2f35), Text = H(0xd9dce1), Mute = H(0x878d96), Faint = H(0x5d636c), Btn = H(0x22252a), BtnB = H(0x353a41), Inv = H(0xe3e5e8), InvT = H(0x15171a), Sel = H(0x2a2e34), Kw = H(0xa7b3c4), Str = H(0xc4b394), Num = H(0xaab9a2), Com = H(0x6a7079), Head = H(0x1e2125), Alt = H(0x17191c), Warn = H(0xc9a86a), Err = H(0xd08a8a) }
            : new Theme { Bg = H(0xf3f4f6), Panel = H(0xffffff), Raise = H(0xf7f8f9), Line = H(0xdcdfe3), Text = H(0x1d2026), Mute = H(0x5f6670), Faint = H(0x9aa0a8), Btn = H(0xffffff), BtnB = H(0xcdd1d6), Inv = H(0x1d2026), InvT = H(0xffffff), Sel = H(0xe9ebee), Kw = H(0x34445c), Str = H(0x7a5a2a), Num = H(0x3f6235), Com = H(0x8a9099), Head = H(0xf1f2f4), Alt = H(0xfafbfb), Warn = H(0x8a6420), Err = H(0xa33b3b) };
    }
}

static class Ui
{
    public static Theme C = Theme.Make(true);
    public static Action<string> Say = s => { };
    public static readonly Font Sans = Pick(9.75f, FontStyle.Regular, "Segoe UI"), Semi = Pick(9.75f, FontStyle.Regular, "Segoe UI Semibold", "Segoe UI"),
        SemiS = Pick(9f, FontStyle.Regular, "Segoe UI Semibold", "Segoe UI"), Small = Pick(8.25f, FontStyle.Regular, "Segoe UI"),
        Italic = Pick(9.75f, FontStyle.Italic, "Segoe UI"),
        Mono = Pick(9.75f, FontStyle.Regular, "Cascadia Mono", "Consolas"), MonoM = Pick(9f, FontStyle.Regular, "Cascadia Mono", "Consolas"),
        MonoS = Pick(8.25f, FontStyle.Regular, "Cascadia Mono", "Consolas"),
        MonoB = Has("Cascadia Mono SemiBold") ? new Font("Cascadia Mono SemiBold", 9.75f) : new Font(Mono.FontFamily, 9.75f, FontStyle.Bold),
        Icon = Pick(10f, FontStyle.Regular, "Segoe Fluent Icons", "Segoe MDL2 Assets"), IconS = Pick(7f, FontStyle.Regular, "Segoe Fluent Icons", "Segoe MDL2 Assets"),
        IconM = Pick(8.5f, FontStyle.Regular, "Segoe Fluent Icons", "Segoe MDL2 Assets");
    public const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    public const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
    public const TextFormatFlags Mid = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
    static bool Has(string n) { try { using (new FontFamily(n)) return true; } catch (ArgumentException) { return false; } }
    public static Font Pick(float size, FontStyle st, params string[] names)
    {
        foreach (var n in names) if (Has(n)) return new Font(n, size, st);
        return new Font(FontFamily.GenericSansSerif, size, st);
    }
    public static void Txt(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags fl) { TextRenderer.DrawText(g, s, f, r, c, fl | TextFormatFlags.NoPrefix); }
    public static int W(string s, Font f) { return TextRenderer.MeasureText(s, f, Size.Empty, F).Width; }
    public static int WrapH(string s, Font f, int w) { return TextRenderer.MeasureText(s, f, new Size(Math.Max(20, w), int.MaxValue), Wrap).Height; }
    public static void Fill(Graphics g, Color c, Rectangle r) { using (var b = new SolidBrush(c)) g.FillRectangle(b, r); }
    public static void HLine(Graphics g, Color c, int x0, int x1, int y) { using (var p = new Pen(c)) g.DrawLine(p, x0, y, x1, y); }
    public static void VLine(Graphics g, Color c, int x, int y0, int y1) { using (var p = new Pen(c)) g.DrawLine(p, x, y0, x, y1); }
    public static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    public static void Buffer(Control c) { typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(c, true, null); }
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
    public static void Scrollbars(Control c) { try { if (c.IsHandleCreated) SetWindowTheme(c.Handle, C.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { } }
}

class Canvas : Control
{
    public Action<Graphics, Canvas> Painter;
    public Canvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }
    protected override void OnPaint(PaintEventArgs e) { if (Painter != null) Painter(e.Graphics, this); }
}

enum Look { Normal, Quiet, Invert }
class FlatBtn : Canvas
{
    public string Glyph; public Look Kind; public bool On; bool hot, down;
    public FlatBtn(string text, string glyph, Look kind) { Glyph = glyph; Kind = kind; Height = 28; Text = text; Fit(); }
    public void Fit() { if (Kind != Look.Invert) Width = Ui.W(Text, Ui.Sans) + (Glyph != null ? 42 : 24); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Fit(); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); hot = down = false; Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var c = Ui.C; var g = e.Graphics; Color bg, fg, gl;
        if (Kind == Look.Invert) { bg = !Enabled ? c.Sel : down ? Ui.Mix(c.Inv, c.InvT, .2) : hot ? Ui.Mix(c.Inv, c.InvT, .1) : c.Inv; fg = gl = Enabled ? c.InvT : c.Faint; }
        else
        {
            bg = Kind == Look.Normal ? c.Btn : (Parent != null ? Parent.BackColor : c.Panel);
            if (On || (Enabled && hot)) bg = c.Sel;
            if (Enabled && down) bg = Ui.Mix(c.Sel, c.Text, .08);
            fg = !Enabled ? c.Faint : (Kind == Look.Quiet && !On && !hot) ? c.Mute : c.Text; gl = Enabled ? c.Mute : c.Faint;
        }
        g.Clear(bg);
        if (Kind == Look.Normal) using (var p = new Pen(c.BtnB)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        var font = Kind == Look.Invert ? Ui.Semi : Ui.Sans; int tw = Ui.W(Text, font), x = (Width - tw - (Glyph != null ? 22 : 0)) / 2;
        if (Glyph != null) { Ui.Txt(g, Glyph, Ui.Icon, new Rectangle(x, 0, 16, Height), gl, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding); x += 22; }
        Ui.Txt(g, Text, font, new Rectangle(x, 0, tw + 6, Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

// toolbar corner: TN tile, product name, and the username as a small signature with one thin cut
class Wordmark : Canvas
{
    static readonly Font F = Ui.Pick(13f, FontStyle.Regular, "Bahnschrift SemiBold SemiConden", "Bahnschrift SemiBold", "Bahnschrift", "Segoe UI Semibold");
    static readonly Font N = Ui.Pick(11.25f, FontStyle.Regular, "Segoe UI Semibold", "Segoe UI");
    const int Tile = 26, TextX = 36;
    public Wordmark() { Size = new Size(TextX + Ui.W(Brand.Name, N) + 6, 34); }
    // letters of s as one path, with a little extra spacing
    GraphicsPath Letters(Graphics g, string s, float spacing)
    {
        var path = new GraphicsPath(); float x = 0, em = 20f;
        using (var f = new Font(F.FontFamily, em, F.Style, GraphicsUnit.Pixel))
            foreach (char ch in s)
            {
                path.AddString(ch.ToString(), F.FontFamily, (int)F.Style, em, new PointF(x, 0), StringFormat.GenericTypographic);
                x += g.MeasureString(ch.ToString(), f, PointF.Empty, StringFormat.GenericTypographic).Width + spacing;
            }
        return path;
    }
    // scale and move a path so it fills width w (or height h) at (x, y)
    static RectangleF Fit(GraphicsPath p, float x, float y, float w, float h)
    {
        var b = p.GetBounds(); float k = w > 0 ? w / b.Width : h / b.Height;
        using (var m = new Matrix()) { m.Translate(x, y); m.Scale(k, k); m.Translate(-b.X, -b.Y); p.Transform(m); }
        return p.GetBounds();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var c = Ui.C; var g = e.Graphics; var back = Parent != null ? Parent.BackColor : c.Panel; g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // TN tile with the cut
        int ty = (Height - Tile) / 2; var tile = c.Dark ? c.Sel : c.Text;
        using (var r = new GraphicsPath())
        {
            int d = 10; r.AddArc(0, ty, d, d, 180, 90); r.AddArc(Tile - d - 1, ty, d, d, 270, 90); r.AddArc(Tile - d - 1, ty + Tile - d - 1, d, d, 0, 90); r.AddArc(0, ty + Tile - d - 1, d, d, 90, 90); r.CloseFigure();
            using (var br = new SolidBrush(tile)) g.FillPath(br, r);
        }
        using (var tn = Letters(g, "TN", 0.5f))
        {
            var b0 = tn.GetBounds(); float h = 12f, w = b0.Width * h / b0.Height;
            Fit(tn, (Tile - w) / 2f, ty + (Tile - h) / 2f, 0, h);
            using (var br = new SolidBrush(Color.FromArgb(236, 238, 241))) g.FillPath(br, tn);
        }
        using (var p = new Pen(tile, 1.5f)) g.DrawLine(p, 3, ty + Tile - 3, Tile - 3, ty + 3);
        // product name, then the username as a small signature of the same width
        int nw = Ui.W(Brand.Name, N);
        g.SmoothingMode = SmoothingMode.None;
        TextRenderer.DrawText(g, Brand.Name, N, new Point(TextX, 0), c.Text, Ui.F);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var sig = Letters(g, Brand.Author, 2.2f))
        {
            var b = Fit(sig, TextX + 1, 22, nw - 1, 0);
            using (var br = new SolidBrush(Ui.Mix(c.Mute, c.Faint, .45))) g.FillPath(br, sig);
            using (var p = new Pen(back, 1.1f)) g.DrawLine(p, b.Left + b.Width * .03f, b.Bottom + b.Height * .3f, b.Right - b.Width * .03f, b.Top - b.Height * .4f);
        }
    }
}

// read-only code view: line numbers, wrapping, quiet syntax colours
class SqlView : Canvas
{
    static readonly HashSet<string> Kw = new HashSet<string>(("SELECT FROM WHERE JOIN LEFT RIGHT INNER OUTER CROSS FULL NATURAL ON USING AS AND OR NOT IN IS NULL GROUP BY ORDER HAVING LIMIT OFFSET " +
        "DISTINCT UNION ALL ANY EXISTS CASE WHEN THEN ELSE END INSERT INTO VALUES UPDATE SET DELETE CREATE TABLE VIEW ALTER DROP ADD PRIMARY KEY FOREIGN REFERENCES " +
        "UNIQUE DEFAULT CHECK CONSTRAINT INDEX ASC DESC LIKE BETWEEN COUNT SUM AVG MIN MAX WITH RECURSIVE INT INTEGER BIGINT SMALLINT TINYINT VARCHAR CHAR DECIMAL " +
        "NUMERIC FLOAT DOUBLE DATE DATETIME TIMESTAMP TIME YEAR TEXT BOOLEAN AUTO_INCREMENT IF REPLACE TRUNCATE COLUMN MODIFY CHANGE RENAME CASCADE RESTRICT " +
        "ROUND NOW CURDATE MONTH DAY IFNULL COALESCE CONCAT UPPER LOWER LENGTH SUBSTRING TRUE FALSE DATEDIFF ENUM DATABASE USE OVER PARTITION").Split(' '));
    const int GW = 38, PX = 12, PY = 6;
    static float cw; static int lh;
    string code = ""; public bool Busy, Gutter = true, Plain, Flat; public int Ink;
    readonly List<string> segs = new List<string>(); readonly List<byte[]> segK = new List<byte[]>(); readonly List<int> segN = new List<int>(); int wrapW = -1;
    public SqlView() { if (cw == 0) { cw = (TextRenderer.MeasureText(new string('0', 101), Ui.Mono, Size.Empty, Ui.F).Width - TextRenderer.MeasureText("0", Ui.Mono, Size.Empty, Ui.F).Width) / 100f; lh = Ui.Mono.Height + 3; } }
    public string Code { get { return code; } set { code = (value ?? "").Replace("\r", "").Replace("\t", "    "); wrapW = -1; Invalidate(); } }
    public int HeightFor(int w) { Wrap(w); return Math.Max(1, segs.Count) * lh + 2 * PY; }
    static bool Word(char c) { return char.IsLetterOrDigit(c) || c == '_' || c == '$'; }
    static byte[] Classify(string s, ref bool block)
    {
        var k = new byte[s.Length]; int j = 0, n = s.Length;
        while (j < n)
        {
            char ch = s[j];
            if (block) { k[j] = 4; if (ch == '*' && j + 1 < n && s[j + 1] == '/') { k[j + 1] = 4; j += 2; block = false; } else j++; continue; }
            if ((ch == '-' && j + 1 < n && s[j + 1] == '-') || ch == '#') { for (; j < n; j++) k[j] = 4; break; }
            if (ch == '/' && j + 1 < n && s[j + 1] == '*') { block = true; k[j] = k[j + 1] = 4; j += 2; continue; }
            if (ch == '\'' || ch == '"' || ch == '`')
            {
                int e = j + 1; while (e < n && s[e] != ch) { if (s[e] == '\\') e++; e++; }
                e = Math.Min(e, n - 1); if (ch != '`') for (int t = j; t <= e; t++) k[t] = 2; j = e + 1; continue;
            }
            if (Word(ch))
            {
                int e = j; while (e < n && Word(s[e])) e++;
                string w = s.Substring(j, e - j); decimal d;
                if (char.IsDigit(ch) && decimal.TryParse(w, NumberStyles.Number, CultureInfo.InvariantCulture, out d)) { while (e < n && (char.IsDigit(s[e]) || s[e] == '.')) e++; for (int t = j; t < e; t++) k[t] = 3; }
                else if (Kw.Contains(w.ToUpperInvariant()) && !(j > 0 && s[j - 1] == '.')) for (int t = j; t < e; t++) k[t] = 1;
                j = e; continue;
            }
            j++;
        }
        return k;
    }
    void Wrap(int w)
    {
        if (w == wrapW) return; wrapW = w; segs.Clear(); segK.Clear(); segN.Clear();
        var lines = code.TrimEnd('\n', ' ').Split('\n'); bool block = false;
        int max = Math.Max(12, (int)((w - (Gutter ? GW : 0) - 2 * PX) / cw));
        for (int i = 0; i < lines.Length; i++)
        {
            string s = lines[i]; var k = Plain ? new byte[s.Length] : Classify(s, ref block); int at = 0; bool first = true;
            do
            {
                int n = Math.Min(max, s.Length - at);
                if (at + n < s.Length) { int sp = s.LastIndexOf(' ', at + n - 1, n); if (sp > at + max / 2) n = sp - at + 1; }
                var kk = new byte[n]; Array.Copy(k, at, kk, 0, n);
                segs.Add(s.Substring(at, n)); segK.Add(kk); segN.Add(first ? i + 1 : 0); at += n; first = false;
            } while (at < s.Length);
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var c = Ui.C; var g = e.Graphics; g.Clear(Flat ? c.Panel : c.Raise); Wrap(Width);
        int x0 = (Gutter ? GW : 0) + PX;
        if (Gutter) Ui.VLine(g, c.Line, GW - 1, 0, Height);
        var col = new[] { Ink == 3 ? c.Err : c.Text, c.Kw, c.Str, c.Num, c.Com };
        for (int i = 0; i < segs.Count; i++)
        {
            int y = PY + i * lh; if (y > e.ClipRectangle.Bottom || y + lh < e.ClipRectangle.Top) continue;
            if (Gutter && segN[i] > 0) Ui.Txt(g, segN[i].ToString(), Ui.Mono, new Rectangle(0, y, GW - 10, lh), c.Faint, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            string s = segs[i]; var k = segK[i]; int a = 0;
            while (a < s.Length)
            {
                int b = a; while (b < s.Length && k[b] == k[a]) b++;
                string run = s.Substring(a, b - a);
                if (run.Trim() != "") TextRenderer.DrawText(g, run, k[a] == 1 && !Busy ? Ui.MonoB : Ui.Mono, new Point((int)(x0 + a * cw), y), Busy ? c.Mute : col[k[a]], Ui.F);
                a = b;
            }
        }
        if (Busy) { int last = Math.Max(0, segs.Count - 1); int len = segs.Count > 0 ? segs[last].Length : 0; Ui.Fill(g, c.Mute, new Rectangle((int)(x0 + len * cw) + 1, PY + last * lh + 2, (int)cw, lh - 4)); }
    }
}

// a mysql -t table, or plain lines between tables
class Block
{
    public List<string> Cols, Types, Lines = new List<string>(); public List<string[]> Rows = new List<string[]>(); public bool[] Num;
    public static List<Block> Parse(List<string> lines)
    {
        var res = new List<Block>(); Block text = null;
        for (int i = 0; i < lines.Count; i++)
        {
            string l = lines[i];
            if (Regex.IsMatch(l, @"^\+[-+]+\+$") && i + 2 < lines.Count && lines[i + 1].StartsWith("|"))
            {
                var cuts = new List<int>(); for (int k = 0; k < l.Length; k++) if (l[k] == '+') cuts.Add(k);
                var b = new Block { Cols = Cells(lines[i + 1], cuts).Select(x => x.Trim()).ToList() };
                var raw = new List<string[]>(); int j = i + 3;
                for (; j < lines.Count && lines[j].StartsWith("|"); j++) raw.Add(Cells(lines[j], cuts));
                b.Finish(raw); res.Add(b); text = null; i = j; continue;
            }
            if (text == null) { text = new Block(); res.Add(text); }
            text.Lines.Add(l);
        }
        return res;
    }
    static string[] Cells(string line, List<int> cuts)
    {
        var r = new string[cuts.Count - 1];
        if (line.Length == cuts[cuts.Count - 1] + 1) { for (int k = 0; k < r.Length; k++) r[k] = line.Substring(cuts[k] + 1, cuts[k + 1] - cuts[k] - 1); return r; }
        var parts = line.Length > 1 ? line.Substring(1, line.Length - 2).Split('|') : new string[0];   // wide characters: split on the bars instead
        for (int k = 0; k < r.Length; k++) r[k] = k < parts.Length ? parts[k] : "";
        return r;
    }
    void Finish(List<string[]> raw)
    {
        int n = Cols.Count; Num = new bool[n]; Types = new List<string>();
        for (int c = 0; c < n; c++)
        {
            bool num = true, any = false, whole = true, date = true, dt = true, time = true; decimal d;
            foreach (var r in raw)
            {
                string v = r[c].Trim(); if (v == "NULL") continue; any = true;
                // mysql pads numbers on the left; text keeps its padding on the right
                if (r[c].Length - r[c].TrimEnd().Length > 1 || !decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) num = false;
                if (v.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0) whole = false;
                if (!Regex.IsMatch(v, @"^\d{4}-\d\d-\d\d$")) date = false;
                if (!Regex.IsMatch(v, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d")) dt = false;
                if (!Regex.IsMatch(v, @"^-?\d+:\d\d:\d\d")) time = false;
            }
            Num[c] = any && num;
            Types.Add(!any ? "null" : Num[c] ? (whole ? "int" : "decimal") : date ? "date" : dt ? "datetime" : time ? "time" : "text");
        }
        foreach (var r in raw) Rows.Add(r.Select(x => { var v = x.Trim(); return v == "NULL" ? null : v; }).ToArray());
    }
}

class Grid : DataGridView
{
    readonly Block b; const int RowH = 24, HeadH = 38, MaxRows = 12;
    public Grid(Block b)
    {
        this.b = b; DoubleBuffered = true; ReadOnly = true;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = AllowUserToOrderColumns = false;
        RowHeadersVisible = false; BorderStyle = BorderStyle.None; CellBorderStyle = DataGridViewCellBorderStyle.Single; EnableHeadersVisualStyles = false;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; ColumnHeadersHeight = HeadH;
        SelectionMode = DataGridViewSelectionMode.CellSelect; RowTemplate.Height = RowH; ScrollBars = ScrollBars.Both; StandardTab = true;
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText;
        Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "", SortMode = DataGridViewColumnSortMode.NotSortable, Frozen = true });
        for (int i = 0; i < b.Cols.Count; i++)
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = b.Cols[i], SortMode = DataGridViewColumnSortMode.NotSortable, Tag = b.Types[i] };
            if (b.Num[i]) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            Columns.Add(col);
        }
        var rows = new List<DataGridViewRow>();
        for (int i = 0; i < b.Rows.Count; i++)
        {
            var r = new DataGridViewRow(); r.CreateCells(this); r.Height = RowH; r.Cells[0].Value = (i + 1).ToString();
            for (int j = 0; j < b.Cols.Count && j < b.Rows[i].Length; j++) r.Cells[j + 1].Value = b.Rows[i][j];
            rows.Add(r);
        }
        Rows.AddRange(rows.ToArray());
        Restyle();
    }
    public void Init()   // needs a handle: measures the columns
    {
        AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
        Columns[0].MinimumWidth = Columns[0].Width = Math.Max(34, Ui.W(b.Rows.Count.ToString(), Ui.Small) + 18);
        for (int i = 1; i < ColumnCount; i++)
        {
            var col = Columns[i];
            int w = Math.Max(col.Width + 10, Math.Max(Ui.W(col.HeaderText, Ui.SemiS), Ui.W((string)col.Tag, Ui.Small)) + 24);
            col.MinimumWidth = Math.Min(Math.Max(w, 60), 420); col.Width = col.MinimumWidth;
        }
    }
    public int HeightFor(int w)
    {
        int sum = 0; for (int i = 0; i < ColumnCount; i++) sum += Columns[i].MinimumWidth;
        bool vs = Rows.Count > MaxRows; int avail = w - (vs ? SystemInformation.VerticalScrollBarWidth : 0) - 1;
        bool hs = sum > avail;
        return HeadH + Math.Min(Rows.Count, MaxRows) * RowH + (hs ? SystemInformation.HorizontalScrollBarHeight : 0) + 1;
    }
    public void Restyle()
    {
        var c = Ui.C; BackgroundColor = c.Panel; GridColor = c.Line;
        var s = DefaultCellStyle; s.BackColor = c.Panel; s.ForeColor = c.Text; s.Font = Ui.Sans; s.SelectionBackColor = c.Sel; s.SelectionForeColor = c.Text; s.Padding = new Padding(6, 0, 6, 0);
        ColumnHeadersDefaultCellStyle.BackColor = c.Head;
        if (IsHandleCreated) { Ui.Scrollbars(this); foreach (Control sb in Controls) if (sb is ScrollBar) Ui.Scrollbars(sb); }
        Invalidate();
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Restyle(); }
    protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
    {
        base.OnCellFormatting(e); if (e.RowIndex < 0) return;
        var c = Ui.C; e.CellStyle.BackColor = e.RowIndex % 2 == 0 ? c.Alt : c.Panel;
        if (e.ColumnIndex > 0 && e.Value == null) { e.Value = "NULL"; e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = c.Faint; e.CellStyle.Font = Ui.Italic; e.FormattingApplied = true; }
    }
    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        if (e.ColumnIndex < 0 || (e.RowIndex >= 0 && e.ColumnIndex > 0)) { base.OnCellPainting(e); return; }
        var c = Ui.C; var r = e.CellBounds; var g = e.Graphics;
        Ui.Fill(g, c.Head, r);
        using (var p = new Pen(c.Line)) { g.DrawLine(p, r.Right - 1, r.Top, r.Right - 1, r.Bottom - 1); g.DrawLine(p, r.Left, r.Bottom - 1, r.Right - 1, r.Bottom - 1); }
        if (e.RowIndex == -1 && e.ColumnIndex > 0)
        {
            var col = Columns[e.ColumnIndex];
            var fl = (b.Num[e.ColumnIndex - 1] ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            Ui.Txt(g, col.HeaderText, Ui.SemiS, new Rectangle(r.X + 8, r.Y + 4, r.Width - 17, 17), c.Text, fl);
            Ui.Txt(g, (string)col.Tag, Ui.Small, new Rectangle(r.X + 8, r.Y + 20, r.Width - 17, 14), c.Faint, fl);
        }
        else if (e.RowIndex >= 0)
            Ui.Txt(g, (e.RowIndex + 1).ToString(), Ui.Small, new Rectangle(r.X, r.Y, r.Width - 9, r.Height - 1), c.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        e.Handled = true;
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Rows.Count > MaxRows) { base.OnMouseWheel(e); return; }
        var f = Parent != null ? Parent.Parent as Feed : null; if (f != null) f.Wheel(e.Delta);
        var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
    }
}

class TabStrip : Canvas
{
    readonly string[] tabs, acts; public int Active; public event Action<int> Tab, Act;
    Rectangle[] tr = new Rectangle[0], ar = new Rectangle[0]; int hot = -1;
    public TabStrip(string first, bool rows) { tabs = new[] { first, "Messages" }; acts = rows ? new[] { "Copy SQL", "Copy rows", "CSV" } : new[] { "Copy SQL" }; }
    void Calc()
    {
        tr = new Rectangle[tabs.Length]; int x = 4;
        for (int i = 0; i < tabs.Length; i++) { int w = Ui.W(tabs[i], Ui.Small) + 20; tr[i] = new Rectangle(x, 0, w, Height - 1); x += w; }
        ar = new Rectangle[acts.Length]; int rx = Width - 6;
        for (int i = acts.Length - 1; i >= 0; i--) { int w = Ui.W(acts[i], Ui.Small) + 34; rx -= w; ar[i] = new Rectangle(rx, 3, w, Height - 7); rx -= 2; }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Calc(); var c = Ui.C; var g = e.Graphics; g.Clear(c.Panel); Ui.HLine(g, c.Line, 0, Width, Height - 1);
        for (int i = 0; i < tabs.Length; i++)
        {
            Ui.Txt(g, tabs[i], Ui.Small, tr[i], i == Active ? c.Text : c.Mute, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (i == Active) Ui.Fill(g, c.Text, new Rectangle(tr[i].X, Height - 3, tr[i].Width, 2));
        }
        for (int i = 0; i < acts.Length; i++)
        {
            var r = ar[i]; if (i == hot) Ui.Fill(g, c.Sel, r);
            Ui.Txt(g, i == 2 ? "\uE74E" : "\uE8C8", Ui.IconM, new Rectangle(r.X + 8, r.Y, 14, r.Height), c.Mute, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            Ui.Txt(g, acts[i], Ui.Small, new Rectangle(r.X + 26, r.Y, r.Width - 26, r.Height), i == hot ? c.Text : c.Mute, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
    protected override void OnMouseMove(MouseEventArgs e) { int h = Array.FindIndex(ar, r => r.Contains(e.Location)); if (h != hot) { hot = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        int t = Array.FindIndex(tr, r => r.Contains(e.Location)); if (t >= 0 && t != Active) { Active = t; Invalidate(); if (Tab != null) Tab(t); return; }
        int a = Array.FindIndex(ar, r => r.Contains(e.Location)); if (a >= 0 && Act != null) Act(a);
    }
}

interface IItem { int Arrange(int w); }

class Feed : Panel
{
    const int Pad = 14, Gap = 12; bool arranging;
    public Feed()
    {   // vertical scrolling only
        DoubleBuffered = true; AutoScroll = false;
        HorizontalScroll.Maximum = 0; HorizontalScroll.Enabled = false; HorizontalScroll.Visible = false; AutoScroll = true;
    }
    protected override Point ScrollToControl(Control c) { return DisplayRectangle.Location; }   // clicking a grid must not jump
    public void Add(Control c) { Controls.Add(c); Arrange(true, true); }
    public void Arrange(bool follow, bool force = false)
    {
        if (arranging) return; arranging = true; int w;
        try
        {
            bool atEnd = -AutoScrollPosition.Y + ClientSize.Height >= DisplayRectangle.Height - 60;
            SuspendLayout();
            w = Width - 2 * Pad - SystemInformation.VerticalScrollBarWidth; int y = Pad;
            foreach (Control c in Controls)
            {
                var it = c as IItem; if (it == null) continue;
                int h = it.Arrange(w); c.SetBounds(Pad + AutoScrollPosition.X, y + AutoScrollPosition.Y, w, h); y += h + Gap;
            }
            AutoScrollMinSize = new Size(0, y - Gap + Pad);
            ResumeLayout(true);
            if (force || (follow && atEnd)) AutoScrollPosition = new Point(0, AutoScrollMinSize.Height);
        }
        finally { arranging = false; }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(false); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.Scrollbars(this); }
    public void Wheel(int delta) { AutoScrollPosition = new Point(0, Math.Max(0, -AutoScrollPosition.Y - delta)); }
}

class Note : Canvas, IItem
{
    readonly int kind;
    public Note(string text, int kind) { Text = text; this.kind = kind; }
    public int Arrange(int w) { return Ui.WrapH(Text, Ui.Sans, w - 4) + 4; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var c = Ui.C; e.Graphics.Clear(c.Bg);
        TextRenderer.DrawText(e.Graphics, Text, Ui.Sans, new Rectangle(2, 2, Width - 4, Height), kind == 3 ? c.Err : kind == 2 ? c.Warn : c.Mute, Ui.Wrap);
    }
}

// one question: the question, its SQL, the result grid and notes
class Entry : Panel, IItem
{
    readonly string tag, question; readonly bool design;
    readonly SqlView editor = new SqlView(); TabStrip tabs; SqlView messages;
    readonly List<Control> results = new List<Control>(); List<Block> tables = new List<Block>();
    readonly List<KeyValuePair<string, int>> foot = new List<KeyValuePair<string, int>>(); readonly List<int> footH = new List<int>(), seps = new List<int>();
    readonly StringBuilder streamed = new StringBuilder(); bool pending, busy = true;
    string text, status = "", sql = ""; int headH, footY; Rectangle textRect;
    public Entry(string tag, string question, bool design)
    {
        this.tag = tag; this.design = design;
        var q = question.Replace("\r", "").Trim(); var ql = q.Split('\n');
        q = ql.Length > 6 ? string.Join("\n", ql.Take(6)) + "\n..." : q;
        this.question = q.Length > 900 ? q.Substring(0, 900) + "..." : q;
        DoubleBuffered = true; ResizeRedraw = true; editor.Busy = true; Controls.Add(editor);
    }
    public int Arrange(int w)
    {
        int inner = w - 2; seps.Clear(); footH.Clear();
        headH = Ui.WrapH(question, Ui.Sans, w - 60) + 16;
        int y = 1 + headH; seps.Add(y); y++;
        bool showEd = text == null && (busy || editor.Code != ""); editor.Visible = showEd;
        if (text != null) { int th = Ui.WrapH(text, Ui.Sans, w - 24); textRect = new Rectangle(12, y + 8, w - 24, th); y += th + 16; }
        else if (showEd)
        {
            int eh = editor.HeightFor(inner); editor.SetBounds(1, y, inner, eh); y += eh;
            if (tabs != null)
            {
                seps.Add(y); y++;
                tabs.SetBounds(1, y, inner, 30); y += 30;
                foreach (var r in results) r.Visible = tabs.Active == 0;
                messages.Visible = tabs.Active == 1;
                foreach (var r in tabs.Active == 0 ? results : new List<Control> { messages })
                {
                    int h = r is Grid ? ((Grid)r).HeightFor(inner) : ((SqlView)r).HeightFor(inner);
                    r.SetBounds(1, y, inner, h); y += h;
                }
            }
        }
        if (busy || foot.Count > 0)
        {
            seps.Add(y); y++; footY = y; y += 6;
            if (busy) { footH.Add(18); y += 18; }
            else foreach (var f in foot) { int h = Ui.WrapH(f.Key, Ui.Small, w - 40) + 3; footH.Add(h); y += h; }
            y += 4;
        }
        return y + 1;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var c = Ui.C; var g = e.Graphics; g.Clear(c.Panel);
        using (var p = new Pen(c.Line)) { g.DrawRectangle(p, 0, 0, Width - 1, Height - 1); foreach (var s in seps) g.DrawLine(p, 1, s, Width - 2, s); }
        Ui.Txt(g, tag, Ui.MonoS, new Rectangle(12, 10, 34, 16), c.Faint, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, question, Ui.Sans, new Rectangle(48, 8, Width - 60, headH), c.Text, Ui.Wrap);
        if (text != null) TextRenderer.DrawText(g, text, Ui.Sans, textRect, c.Text, Ui.Wrap);
        if (footH.Count == 0) return;
        int y = footY + 6;
        if (busy) { Ui.Txt(g, status, Ui.Small, new Rectangle(12, y, Width - 24, 18), c.Mute, Ui.Mid); return; }
        for (int i = 0; i < foot.Count && i < footH.Count; i++)
        {
            int k = foot[i].Value; var col = k == 3 ? c.Err : k == 2 ? c.Warn : c.Mute;
            if (k == 1) Ui.Fill(g, c.Mute, new Rectangle(12, y + 5, 7, 7));
            TextRenderer.DrawText(g, foot[i].Key, Ui.Small, new Rectangle(k == 1 ? 26 : 12, y, Width - 40, footH[i]), col, Ui.Wrap);
            y += footH[i];
        }
    }
    void Relayout() { var f = Parent as Feed; if (f != null) f.Arrange(true); Invalidate(); }
    void Later(Action a) { try { if (IsHandleCreated) BeginInvoke(a); } catch (InvalidOperationException) { } }
    public void Stream(string s)
    {
        lock (streamed)
        {
            if (s.Contains("-- correcting:")) streamed.Length = 0; else streamed.Append(s);
            if (pending) return; pending = true;
        }
        Later(() => { string t; lock (streamed) { t = streamed.ToString(); pending = false; } if (!busy) return; editor.Code = t.TrimStart('\n', ' '); Relayout(); });
    }
    public void SetStatus(string s) { Later(() => { status = s; Invalidate(); }); }
    public void Stop(string why, int kind)
    {
        busy = false; editor.Busy = false; foot.Clear(); foot.Add(new KeyValuePair<string, int>(why, kind)); Relayout();
    }
    static SqlView Mono(string s, int ink) { return new SqlView { Gutter = false, Plain = true, Flat = true, Ink = ink, Code = s }; }
    public void Finish(Answer a)
    {
        busy = false; editor.Busy = false; foot.Clear();
        if (a.IsText) { text = a.Text; Relayout(); return; }
        sql = a.Sql; editor.Code = a.Sql;
        var blocks = Block.Parse(a.Ok || design ? MainForm.OutLines(a.Output) : new List<string>());
        tables = blocks.Where(b => b.Cols != null).ToList();
        var said = blocks.Where(b => b.Cols == null).SelectMany(b => b.Lines).ToList();
        if (design) { tables.Clear(); results.Add(Mono(a.Output.Trim() == "" ? "No tables were created." : a.Output.TrimEnd(), 0)); }
        else if (!a.Ok) results.Add(Mono(a.Error == "" ? "No result." : a.Error, 3));
        else if (tables.Count == 0) results.Add(Mono(said.Count > 0 ? string.Join("\n", said) : "Done.", 0));
        else foreach (var t in tables.Take(5)) results.Add(new Grid(t));
        var m = new List<string>();
        if (!design) m.AddRange(said);
        if (!a.Ok && a.Error != "") m.Add("Error: " + a.Error);
        foreach (var n in a.Notes) m.Add("Check: " + n);
        m.Add((design ? "Designed" : "Answered") + " in " + a.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s.");
        messages = Mono(string.Join("\n", m), 0); messages.Visible = false;
        tabs = new TabStrip(design ? "Relationships" : "Result", tables.Count > 0);
        tabs.Tab += i => Relayout(); tabs.Act += Act;
        Controls.Add(tabs); Controls.Add(messages);
        foreach (var r in results) { Controls.Add(r); var gr = r as Grid; if (gr != null) gr.Init(); }
        if (design) foot.Add(new KeyValuePair<string, int>(a.Ok ? "All tables were created on MariaDB without errors   " + a.Seconds.ToString("0") + " s" : "Problem in this design: " + a.Error, a.Ok ? 1 : 3));
        else if (a.Ok)
        {
            var parts = new List<string> { "Ran on MariaDB" }; int rows = tables.Sum(t => t.Rows.Count);
            if (tables.Count > 0) parts.Add(rows + (rows == 1 ? " row" : " rows") + (tables.Any(t => t.Rows.Count >= 300) ? " (first 300)" : ""));
            parts.Add(a.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            foot.Add(new KeyValuePair<string, int>(string.Join("    ", parts), 1));
        }
        else foot.Add(new KeyValuePair<string, int>("Could not get this one to run: " + a.Error, 3));
        foreach (var n in a.Notes) foot.Add(new KeyValuePair<string, int>("Check this " + (design ? "design" : "answer") + ": " + n + ".", 2));
        Relayout();
    }
    public void Restyle() { foreach (var g in results.OfType<Grid>()) g.Restyle(); Invalidate(true); }
    void Act(int i)
    {
        try
        {
            if (i == 0) { if (sql != "") { Clipboard.SetText(sql); Ui.Say("SQL copied."); } }
            else if (i == 1) { Clipboard.SetText(Table("\t", v => v ?? "NULL")); Ui.Say("Rows copied with their headers. Paste them into Excel or Word."); }
            else using (var d = new SaveFileDialog { Filter = "CSV file|*.csv", FileName = "result.csv" })
                    if (d.ShowDialog(FindForm()) == DialogResult.OK) { File.WriteAllText(d.FileName, Table(",", Csv), new UTF8Encoding(true)); Ui.Say("Saved " + Path.GetFileName(d.FileName) + "."); }
        }
        catch (Exception x) { Ui.Say("Could not do that: " + x.Message); }
    }
    string Table(string sep, Func<string, string> cell)
    {
        var sb = new StringBuilder();
        foreach (var t in tables)
        {
            if (sb.Length > 0) sb.Append("\r\n");
            sb.Append(string.Join(sep, t.Cols.Select(cell))).Append("\r\n");
            foreach (var r in t.Rows) sb.Append(string.Join(sep, r.Select(cell))).Append("\r\n");
        }
        return sb.ToString();
    }
    static string Csv(string v) { if (v == null) return ""; return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v; }
}

class Schema : TreeView
{
    public Schema()
    {
        DoubleBuffered = true; DrawMode = TreeViewDrawMode.OwnerDrawAll; ShowLines = ShowPlusMinus = ShowRootLines = false;
        FullRowSelect = true; HotTracking = false; ItemHeight = 22; BorderStyle = BorderStyle.None; Indent = 4;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.Scrollbars(this); }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x203) m.Msg = 0x201; base.WndProc(ref m); }   // double click = click
    protected override void OnNodeMouseClick(TreeNodeMouseClickEventArgs e) { base.OnNodeMouseClick(e); if (e.Node.Level == 0 && e.Button == MouseButtons.Left) e.Node.Toggle(); }
    protected override void OnDrawNode(DrawTreeNodeEventArgs e)
    {
        if (e.Bounds.Height == 0 || e.Bounds.Y < -50) return;
        var c = Ui.C; var g = e.Graphics; var r = new Rectangle(0, e.Bounds.Y, ClientSize.Width, e.Bounds.Height);
        var t = e.Node.Tag as Table;
        Ui.Fill(g, (t != null && e.Node.IsExpanded) || (e.State & TreeNodeStates.Selected) != 0 ? c.Sel : c.Panel, r);
        if (t != null)
        {
            string count = t.IsView ? "view" : t.Rows.ToString(); int nw = Ui.W(count, Ui.Small);
            Ui.Txt(g, e.Node.IsExpanded ? "\uE70D" : "\uE76C", Ui.IconS, new Rectangle(10, r.Y, 12, r.Height), c.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            Ui.Txt(g, t.Name, Ui.Sans, new Rectangle(26, r.Y, r.Width - 44 - nw, r.Height), c.Text, Ui.Mid);
            Ui.Txt(g, count, Ui.Small, new Rectangle(r.Width - nw - 10, r.Y, nw + 2, r.Height), c.Faint, Ui.Mid);
            return;
        }
        var col = e.Node.Tag as Column; if (col == null) return;
        string mark = col.Pk ? "PK" : col.Ref != null ? "FK" : "", type = col.Type.ToLowerInvariant();
        string name = col.Name + (col.Ref != null ? " \u2192 " + col.Ref.Split('.')[0] : "");
        int tw = Math.Min(Ui.W(type, Ui.MonoS), 86);
        Ui.Txt(g, mark, Ui.Small, new Rectangle(28, r.Y, 22, r.Height), c.Faint, Ui.Mid);
        Ui.Txt(g, name, Ui.MonoM, new Rectangle(50, r.Y, r.Width - 66 - tw, r.Height), c.Mute, Ui.Mid);
        Ui.Txt(g, type, Ui.MonoS, new Rectangle(r.Width - tw - 10, r.Y, tw + 2, r.Height), c.Faint, Ui.Mid);
    }
}

class MainForm : Form
{
    readonly Assistant ai = new Assistant();
    readonly Feed feed = new Feed(); readonly Schema tree = new Schema(); readonly TextBox ask = new TextBox(); readonly Canvas placeholder = new Canvas();
    readonly FlatBtn open = new FlatBtn("Open .sql", "\uE8E5", Look.Normal), design = new FlatBtn("Design from scenario", "\uE70F", Look.Normal),
        reset = new FlatBtn("Reset", "\uE72C", Look.Normal), save = new FlatBtn("Save answers", "\uE74E", Look.Normal),
        keep = new FlatBtn("Keep changes: off", null, Look.Quiet), guideBtn = new FlatBtn("Guide", "\uE897", Look.Quiet),
        theme = new FlatBtn("Light", "\uE706", Look.Quiet), send = new FlatBtn("Ask", "\uE724", Look.Invert);
    readonly Panel top = new Panel(), side = new Panel(), guide = new Panel(), askBar = new Panel(), gap = new Panel(), box = new Panel(), boxIn = new Panel();
    readonly Canvas status = new Canvas(), sideHead = new Canvas(), guideBody = new Canvas(), hint = new Canvas(); readonly Wordmark mark = new Wordmark();
    readonly List<int> topSeps = new List<int>();
    bool ready, busy; string dbFile, statusText = "", dbText = ""; int qNo;
    readonly StringBuilder sqlLog = new StringBuilder("-- Made with " + Brand.Line + "\r\n\r\n");
    static readonly string Settings = Paths.At("settings.txt");
    static readonly string[][] Steps = {
        new[] { "Open a database", "Click Open .sql and pick a script, or drag it onto this window. It loads into a private sandbox; your file is never changed." },
        new[] { "Ask in plain English", "Type one question, or paste a numbered list from a lab sheet. Ctrl+Enter sends. Press Stop to cancel." },
        new[] { "Check the result", "Every answer is run before you see it. Read the grid, then use Copy SQL, Copy rows or CSV. Notes under a result point at anything to double-check. " +
            "For triggers and procedures, add \"Test it by ...\" to the question: the tests run too, and an error the trigger is meant to raise is shown under Messages as expected." },
        new[] { "Design from a scenario", "No .sql file? Paste the scenario text and press Design from scenario. You get CREATE TABLE statements with keys, and the new tables become the open database." },
        new[] { "Keep changes", "Off (default): after a question that changes data (INSERT, UPDATE, DELETE, CREATE, ALTER), the data goes back to the original, so every question starts fresh. " +
            "On: a change that ran without errors stays, so the next question sees it (for example, add a column, then fill it). SELECT questions work the same either way." },
        new[] { "Save and reset", "Save answers writes every question and its SQL to one .sql file. Reset reloads the original data at any time. Your own .sql file is never changed." } };

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    int Margin0() { try { return ask.IsHandleCreated ? (int)((long)SendMessage(ask.Handle, 0xD4, IntPtr.Zero, IntPtr.Zero) & 0xFFFF) : 1; } catch { return 1; } }   // EM_GETMARGINS
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    public MainForm(string file)
    {
        Text = Brand.Line + " (offline)";
        var wa = Screen.PrimaryScreen.WorkingArea; Size = new Size(Math.Min(1180, wa.Width - 40), Math.Min(760, wa.Height - 40)); MinimumSize = new Size(900, 540);
        StartPosition = FormStartPosition.CenterScreen; Font = Ui.Sans; AllowDrop = true; KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        try { if (File.Exists(Settings) && File.ReadAllText(Settings).Contains("theme=light")) Ui.C = Theme.Make(false); } catch { }
        DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
        DragDrop += (s, e) => { var f = (string[])e.Data.GetData(DataFormats.FileDrop); if (f.Length > 0) LoadDb(f[0]); };

        top.Dock = DockStyle.Top; top.Height = 46; Ui.Buffer(top);
        top.Controls.AddRange(new Control[] { mark, open, design, reset, save, keep, guideBtn, theme });
        top.Resize += (s, e) => LayoutTop();
        top.Paint += (s, e) => { var c = Ui.C; Ui.HLine(e.Graphics, c.Line, 0, top.Width, top.Height - 1); foreach (var x in topSeps) Ui.VLine(e.Graphics, c.Line, x, 13, 32); };

        side.Dock = DockStyle.Left; side.Width = 220; side.Padding = new Padding(0, 0, 1, 0);
        sideHead.Dock = DockStyle.Top; sideHead.Height = 30;
        sideHead.Painter = (g, cv) => { var c = Ui.C; g.Clear(c.Panel); Ui.Txt(g, "SCHEMA", Ui.Small, new Rectangle(12, 0, 100, 29), c.Mute, Ui.Mid); Ui.Txt(g, "rows", Ui.Small, new Rectangle(cv.Width - 60, 0, 50, 29), c.Mute, Ui.Mid | TextFormatFlags.Right); Ui.HLine(g, c.Line, 0, cv.Width, 29); };
        tree.Dock = DockStyle.Fill; side.Controls.Add(tree); side.Controls.Add(sideHead);

        guide.Dock = DockStyle.Right; guide.Width = 300; guide.Padding = new Padding(1, 0, 0, 0); guide.Visible = false; guide.AutoScroll = true;
        guideBody.Dock = DockStyle.Top; guideBody.Painter = (g, cv) => PaintGuide(g, cv); guideBody.Height = 900;
        guide.Resize += (s, e) => guideBody.Height = PaintGuide(null, guideBody);
        guideBody.MouseClick += (s, e) => { if (e.X > guideBody.Width - 40 && e.Y < 32) ToggleGuide(); };
        guide.Controls.Add(guideBody);

        askBar.Dock = DockStyle.Bottom; askBar.Padding = new Padding(14, 12, 14, 12);
        send.Dock = DockStyle.Right; send.Width = 96; gap.Dock = DockStyle.Right; gap.Width = 8;
        box.Dock = DockStyle.Fill; box.Padding = new Padding(1); boxIn.Dock = DockStyle.Fill; boxIn.Padding = new Padding(10, 8, 10, 2);
        hint.Dock = DockStyle.Bottom; hint.Height = 16;
        hint.Painter = (g, cv) => { g.Clear(Ui.C.Bg); Ui.Txt(g, "Ctrl+Enter to send", Ui.Small, new Rectangle(Margin0(), 0, cv.Width, cv.Height), Ui.C.Faint, TextFormatFlags.NoPadding); };
        ask.Dock = DockStyle.Fill; ask.BorderStyle = BorderStyle.None; ask.Multiline = true; ask.AcceptsReturn = true; ask.MaxLength = 100000; ask.Font = Ui.Sans;
        placeholder.Painter = (g, cv) => { g.Clear(Ui.C.Bg); Ui.Txt(g, "Ask a question, paste a numbered list, or paste a scenario", Ui.Sans, new Rectangle(Margin0(), 0, cv.Width, cv.Height), Ui.C.Faint, TextFormatFlags.NoPadding); };
        placeholder.Bounds = new Rectangle(0, 0, 600, ask.Font.Height + 2); placeholder.Cursor = Cursors.IBeam;
        placeholder.Click += (s, e) => ask.Focus(); ask.Controls.Add(placeholder);
        boxIn.Controls.Add(ask); boxIn.Controls.Add(hint); box.Controls.Add(boxIn);
        askBar.Controls.Add(box); askBar.Controls.Add(gap); askBar.Controls.Add(send);

        status.Dock = DockStyle.Bottom; status.Height = 24; status.Painter = PaintStatus;
        feed.Dock = DockStyle.Fill;
        Controls.Add(feed); Controls.Add(guide); Controls.Add(side); Controls.Add(askBar); Controls.Add(status); Controls.Add(top);

        open.Click += (s, e) => OpenDialog();
        send.Click += (s, e) => { if (busy) { ai.Llm.Cancel = true; SetStatus("Stopping..."); } else Go(); };
        design.Click += (s, e) => GoDesign();
        reset.Click += (s, e) =>
        {
            if (dbFile == null) { SetStatus("There is no database to reset yet."); return; }
            Bg("Resetting the database...", () => { ai.ResetDb(); UI(FillTree); Note("The database was reset to its original data.", 0); });
        };
        save.Click += (s, e) => { using (var d = new SaveFileDialog { Filter = "SQL file|*.sql", FileName = "answers.sql" }) if (d.ShowDialog(this) == DialogResult.OK) { File.WriteAllText(d.FileName, sqlLog.ToString(), new UTF8Encoding(true)); SetStatus("Saved " + Path.GetFileName(d.FileName) + "."); } };
        keep.Click += (s, e) => { ai.KeepChanges = !ai.KeepChanges; keep.On = ai.KeepChanges; keep.Text = "Keep changes: " + (ai.KeepChanges ? "on" : "off"); LayoutTop(); };
        guideBtn.Click += (s, e) => ToggleGuide();
        theme.Click += (s, e) => SetTheme(!Ui.C.Dark);
        ask.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && e.Control) { e.SuppressKeyPress = true; if (!busy) Go(); } };
        ask.TextChanged += (s, e) => Grow();
        ask.GotFocus += (s, e) => box.BackColor = Ui.C.Mute; ask.LostFocus += (s, e) => box.BackColor = Ui.C.BtnB;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.F1) { ToggleGuide(); e.Handled = true; } else if (e.Control && e.KeyCode == Keys.O && !busy) { OpenDialog(); e.Handled = true; } };
        FormClosing += (s, e) => { ai.Llm.Cancel = true; Hide(); ai.Stop(); };
        Ui.Say = SetStatus;

        Grow(); ApplyTheme();
        feed.Add(new Note("Open a .sql file (or drag one onto this window), then ask questions in plain English: one at a time, or a numbered list. " +
            "No .sql file? Paste a scenario and press Design from scenario. Press Guide (F1) for help.", 0));
        Shown += (s, e) => { Ui.Scrollbars(ask); ask.Focus(); };
        Shown += (s, e) => Bg("Starting the database and the model (slow pendrives need a minute)...", () =>
        {
            Exception err = null;
            var t = new Thread(() => { try { ai.Llm.Start(); } catch (Exception x) { err = x; } }); t.Start();
            ai.Db.Start(); t.Join(); if (err != null) throw err;
            ready = true;
            if (file != null) { Thread.Sleep(50); BeginInvoke((Action)(() => LoadDb(file))); }
        });
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); TitleBar(); }
    void TitleBar()
    {
        if (!IsHandleCreated) return; var c = Ui.C;
        try
        {
            int dark = c.Dark ? 1 : 0, cap = c.Panel.R | c.Panel.G << 8 | c.Panel.B << 16, txt = c.Text.R | c.Text.G << 8 | c.Text.B << 16;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4); DwmSetWindowAttribute(Handle, 35, ref cap, 4); DwmSetWindowAttribute(Handle, 36, ref txt, 4);
        }
        catch { }
    }
    void SetTheme(bool dark)
    {
        Ui.C = Theme.Make(dark);
        try { File.WriteAllText(Settings, "theme=" + (dark ? "dark" : "light") + "\r\n"); } catch { }
        ApplyTheme();
    }
    void ApplyTheme()
    {
        var c = Ui.C;
        BackColor = c.Bg; ForeColor = c.Text; top.BackColor = askBar.BackColor = gap.BackColor = c.Panel; side.BackColor = guide.BackColor = c.Line;
        box.BackColor = ask.Focused ? c.Mute : c.BtnB; boxIn.BackColor = ask.BackColor = c.Bg; ask.ForeColor = c.Text;
        feed.BackColor = c.Bg; tree.BackColor = c.Panel; tree.ForeColor = c.Text;
        theme.Text = c.Dark ? "Light" : "Dark"; theme.Glyph = c.Dark ? "\uE706" : "\uE708"; LayoutTop();
        foreach (var en in feed.Controls.OfType<Entry>()) en.Restyle();
        Ui.Scrollbars(feed); Ui.Scrollbars(tree); Ui.Scrollbars(ask); Ui.Scrollbars(guide);
        TitleBar(); Invalidate(true);
    }
    void LayoutTop()
    {
        topSeps.Clear(); int h = top.Height - 1, x = 12, rx = top.Width - 10;
        foreach (var c in new Control[] { theme, guideBtn, keep })
        {
            rx -= c.Width; c.Location = new Point(rx, (h - c.Height) / 2); rx -= 4;
            if (c == guideBtn) { rx -= 6; topSeps.Add(rx); rx -= 7; }
        }
        var left = new Control[] { open, design, reset, save }; int need = left.Sum(c => c.Width + 6) + 12;
        bool fits = x + mark.Width + 32 + need < rx; mark.Visible = fits;
        if (fits) { mark.Location = new Point(x, (h - mark.Height) / 2); x += mark.Width + 16; topSeps.Add(x); x += 16; }
        foreach (var c in left) { c.Location = new Point(x, (h - c.Height) / 2); x += c.Width + 6; if (c == reset) { x += 4; topSeps.Add(x); x += 7; } }
        top.Invalidate();
    }
    void Grow()
    {
        int lines = Math.Max(1, ask.GetLineFromCharIndex(ask.TextLength) + 1), show = Math.Min(lines, 8);
        var sb = lines > 8 ? ScrollBars.Vertical : ScrollBars.None; if (ask.ScrollBars != sb) ask.ScrollBars = sb;
        askBar.Height = 24 + 2 + 10 + 16 + show * ask.Font.Height + 4; placeholder.Visible = ask.TextLength == 0;
    }
    void ToggleGuide() { guide.Visible = !guide.Visible; guideBtn.On = guide.Visible; guideBtn.Invalidate(); }
    int PaintGuide(Graphics g, Canvas cv)   // g == null: only measure
    {
        var c = Ui.C; int w = cv.Width;
        if (g == null)
        {
            int h = 33;
            foreach (var st in Steps) h += 31 + Ui.WrapH(st[1], Ui.Sans, w - 52) + 13;
            return h + 24 + Ui.WrapH(GuideTip, Ui.Sans, w - 52) + 16;
        }
        g.Clear(c.Panel);
        Ui.Txt(g, "User guide", Ui.Semi, new Rectangle(14, 0, w - 60, 32), c.Text, Ui.Mid);
        Ui.Txt(g, "\uE8BB", Ui.IconS, new Rectangle(w - 30, 0, 16, 32), c.Mute, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        Ui.HLine(g, c.Line, 0, w, 32); int y = 33;
        for (int i = 0; i < Steps.Length; i++)
        {
            int bh = Ui.WrapH(Steps[i][1], Ui.Sans, w - 52);
            Ui.Txt(g, (i + 1).ToString(), Ui.MonoS, new Rectangle(14, y + 13, 16, 16), c.Faint, TextFormatFlags.NoPadding);
            Ui.Txt(g, Steps[i][0], Ui.Semi, new Rectangle(36, y + 10, w - 50, 20), c.Text, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Steps[i][1], Ui.Sans, new Rectangle(36, y + 31, w - 52, bh), c.Mute, Ui.Wrap);
            y += 31 + bh + 12; Ui.HLine(g, c.Line, 0, w, y); y++;
        }
        TextRenderer.DrawText(g, GuideTip, Ui.Sans, new Rectangle(36, y + 12, w - 52, Ui.WrapH(GuideTip, Ui.Sans, w - 52)), c.Mute, Ui.Wrap);
        return 0;
    }
    const string GuideTip = "Answers are drafts from a small offline model. Check them before you submit.\r\n\r\nShortcuts: Ctrl+Enter ask, Ctrl+O open, F1 this guide.";
    void PaintStatus(Graphics g, Canvas cv)
    {
        var c = Ui.C; g.Clear(c.Panel); Ui.HLine(g, c.Line, 0, cv.Width, 0);
        string right = (dbText != "" ? dbText + "        " : "") + Brand.Name + " " + Brand.Version + " by " + Brand.Author; int rw = Ui.W(right, Ui.Small);
        Ui.Txt(g, statusText, Ui.Small, new Rectangle(10, 1, cv.Width - rw - 40, 23), c.Mute, Ui.Mid);
        Ui.Txt(g, right, Ui.Small, new Rectangle(cv.Width - rw - 12, 1, rw + 2, 23), c.Mute, Ui.Mid);
    }
    void OpenDialog() { using (var d = new OpenFileDialog { Filter = "SQL files|*.sql;*.txt|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) LoadDb(d.FileName); }
    void UI(Action a) { try { if (InvokeRequired) BeginInvoke(a); else a(); } catch (InvalidOperationException) { } }
    T Sync<T>(Func<T> f) { return InvokeRequired ? (T)Invoke(f) : f(); }
    void SetStatus(string s) { UI(() => { statusText = s; status.Invalidate(); }); }
    void Note(string s, int kind) { UI(() => feed.Add(new Note(s, kind))); }
    Entry AddEntry(string tag, string q, bool isDesign) { var en = new Entry(tag, q, isDesign); feed.Add(en); return en; }
    void Bg(string what, Action work)
    {
        if (busy) return; busy = true; SetStatus(what); Toggle();
        var t = new Thread(() =>
        {
            string end = "Ready.";
            try { work(); }
            catch (OperationCanceledException) { end = "Stopped."; }
            catch (Exception x) { end = "Problem: " + x.Message.Split('\n')[0]; Note(x.Message.Trim(), 3); }
            busy = false;
            UI(() => { Toggle(); if (ready && dbFile == null && end == "Ready.") end = "Ready. Open a .sql database file, or paste a scenario and press Design from scenario."; statusText = end; status.Invalidate(); });
        });
        t.IsBackground = true; t.Start();
    }
    void Toggle()
    {
        open.Enabled = design.Enabled = reset.Enabled = keep.Enabled = !busy;
        bool stop = busy && ready; send.Text = stop ? "Stop" : "Ask"; send.Glyph = stop ? "\uE71A" : "\uE724"; send.Enabled = ready; send.Invalidate();
    }

    void LoadDb(string f)
    {
        if (!ready) { SetStatus("Still starting, please wait."); return; }
        Bg("Loading the database...", () =>
        {
            ai.Open(f); dbFile = f;
            UI(() => { FillTree(); ask.Focus(); });
            Note("Loaded " + Path.GetFileName(f) + ": database " + ai.Db.Db + ", " + ai.Db.Tables.Count + " tables. Your file itself is never changed.", 0);
            if (ai.Db.LoadWarnings != "") Note("Some statements in the file failed:\n" + string.Join("\n", ai.Db.LoadWarnings.Split('\n').Take(5)), 2);
            SetStatus("Reading the schema into the model (once per database)...");
            ai.Warm();
        });
    }
    void FillTree()
    {
        var expanded = new HashSet<string>(tree.Nodes.Cast<TreeNode>().Where(n => n.IsExpanded).Select(n => n.Text));
        tree.BeginUpdate(); tree.Nodes.Clear();
        foreach (var t in ai.Db.Tables)
        {
            var n = tree.Nodes.Add(t.Name); n.Tag = t;
            foreach (var c in t.Cols) n.Nodes.Add(c.Name).Tag = c;
            if (expanded.Contains(t.Name)) n.Expand();
        }
        tree.EndUpdate();
        dbText = ai.Db.Db == "" ? "" : "Database " + ai.Db.Db + "  \u00b7  " + ai.Db.Tables.Count + (ai.Db.Tables.Count == 1 ? " table" : " tables");
        status.Invalidate();
    }
    void GoDesign()
    {
        if (!ready) { SetStatus("Still starting, please wait."); return; }
        string text = ask.Text.Replace("\r", "").Trim();
        if (text.Length < 40) { SetStatus("Paste the scenario into the box below first."); ask.Focus(); return; }
        if (busy) return;
        ask.Clear(); string before = dbFile;
        Bg("Designing the database...", () =>
        {
            var en = Sync(() => AddEntry("DB", text, true));
            Answer a = null; string keepOld = null;
            if (before != null) { keepOld = Path.Combine(Paths.Work, "before.sql"); File.Copy(before, keepOld, true); }
            try { a = ai.Design(text, s => { SetStatus(s); en.SetStatus(s); }, en.Stream); }
            catch (OperationCanceledException) { UI(() => en.Stop("Stopped.", 0)); throw; }
            catch (Exception) { UI(() => en.Stop("Stopped because of an error (see below).", 3)); throw; }
            finally
            {   // stopped or failed: bring the previous database back
                if (a == null || a.Output == "")
                {
                    if (keepOld != null) { if (before == Assistant.DesignFile) File.Copy(keepOld, before, true); ai.Open(before); }
                    else { ai.Db.Tables.Clear(); ai.Db.Db = ""; }
                    UI(FillTree);
                }
            }
            UI(() => en.Finish(a));
            if (a.Sql != "") sqlLog.AppendLine("/* " + text.Replace("*/", "* /").Replace("\n", "\r\n") + " */\r\n" + a.Sql.Replace("\n", "\r\n") + "\r\n");
            if (a.Output == "") return;
            dbFile = Assistant.DesignFile; UI(FillTree);
            Note("This design is now the open database" + (before != null ? " (it replaced " + Path.GetFileName(before) + ")" : "") + ". The tables are empty; you can ask questions about them.", 0);
            SetStatus("Reading the schema into the model (once per database)..."); ai.Warm();
        });
    }
    void Go()
    {
        if (Assistant.IsDesign(ask.Text)) { GoDesign(); return; }
        if (!ready) { SetStatus("Still starting, please wait."); return; }
        if (dbFile == null) { SetStatus("Open a database file first, or press Design from scenario."); return; }
        var qs = Assistant.Split(ask.Text); if (qs.Count == 0 || busy) return;
        ask.Clear();
        Bg("Thinking...", () =>
        {
            for (int i = 0; i < qs.Count; i++)
            {
                string q = qs[i], tag = qs.Count > 1 ? "Question " + (i + 1) + " of " + qs.Count + ": " : "";
                var en = Sync(() => AddEntry("Q" + (++qNo), q, false));
                Answer a;
                try { a = ai.Ask(q, s => { SetStatus(tag + s); en.SetStatus(s); }, en.Stream); }
                catch (OperationCanceledException) { UI(() => en.Stop("Stopped.", 0)); throw; }
                catch (Exception) { UI(() => en.Stop("Stopped because of an error (see below).", 3)); throw; }
                UI(() => en.Finish(a));
                if (a.IsText) sqlLog.AppendLine("-- " + q + "\r\n/* " + a.Text.Replace("*/", "* /") + " */\r\n");
                else sqlLog.AppendLine("-- " + (i + 1) + ". " + q + "\r\n" + a.Sql.Replace("\n", "\r\n") + "\r\n");
                UI(FillTree);
            }
        });
    }
    // the mysql client's output without the echoed statements and timings
    public static List<string> OutLines(string o)
    {
        var res = new List<string>(); bool echo = false;
        foreach (var l in (o ?? "").Replace("\r", "").Split('\n'))
        {
            if (Regex.IsMatch(l, "^-{10,}$")) { echo = !echo; continue; }
            if (echo || l.StartsWith("Bye") || l.Trim() == "") continue;
            res.Add(Regex.Replace(l, @" \(\d+[\d.]* sec\)$| \([\d.]+ sec\)", ""));
        }
        while (res.Count > 0 && res[0].StartsWith("Query OK, 0 rows")) res.RemoveAt(0);
        return res;
    }
    public static string Pretty(string o)
    {
        var res = OutLines(o);
        if (res.Count == 0) return "Done.";
        if (res.Count > 70) return string.Join("\n", res.Take(60)) + "\n... (" + (res.Count - 60) + " more lines)";
        return string.Join("\n", res);
    }
}

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // leftovers of a previous crash
        try { foreach (var d in Directory.GetDirectories(Path.GetTempPath(), "TextToSQL_*")) { int id; if (int.TryParse(Path.GetFileName(d).Substring(10), out id) && id != Process.GetCurrentProcess().Id) { bool alive = true; try { Process.GetProcessById(id); } catch (ArgumentException) { alive = false; } if (!alive) Directory.Delete(d, true); } } } catch { }
        Directory.CreateDirectory(Paths.Work);
        if (args.Length >= 4 && args[0] == "--cli") return Cli(args);
        if (args.Length >= 3 && args[0] == "--design") return CliDesign(args);
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(args.Length > 0 && File.Exists(args[0]) ? args[0] : null));
        return 0;
    }
    // TextToSQL.exe --design scenario.txt result.txt
    static int CliDesign(string[] a)
    {
        var ai = new Assistant();
        try
        {
            ai.Db.Start(); ai.Llm.Start();
            var r = ai.Design(File.ReadAllText(a[1]), s => { }, null);
            File.WriteAllText(a[2], r.Sql + "\n\n== ok=" + r.Ok + " tries=" + r.Tries + " seconds=" + r.Seconds.ToString("0.0") + " error=" + r.Error + "\n== notes: " + string.Join(" | ", r.Notes) + "\n" + r.Output, new UTF8Encoding(false));
            return 0;
        }
        catch (Exception x) { File.WriteAllText(a[2], x.ToString()); return 1; }
        finally { ai.Stop(); }
    }
    // TextToSQL.exe --cli database.sql questions.txt answers.json
    static int Cli(string[] a)
    {
        var ai = new Assistant();
        try
        {
            ai.Db.Start(); ai.Llm.Start(); ai.Open(a[1]); ai.Warm();
            var list = new List<object>();
            foreach (var q in Assistant.Split(File.ReadAllText(a[2])))
            {
                var r = ai.Ask(q, s => { }, null);
                string verdict = "";
                if (a.Length > 4)
                {   // gold file: one block per question, separated by lines of ###; "-- PROBE" starts a state check
                    var g = Regex.Split(File.ReadAllText(a[4]).Replace("\r", ""), @"^###.*\n", RegexOptions.Multiline).Where(x => x.Trim() != "").ToArray()[list.Count];
                    var gp = Regex.Split(g, "-- PROBE"); string probe = gp.Length > 1 ? gp[1] : "";
                    Func<string, List<string>> run = x => { if (probe != "") { ai.Db.Reset(); ai.Db.Rows(x); } return ai.Db.Rows(probe != "" ? probe : x).Select(z => string.Join("|", z)).ToList(); };
                    var go = run(gp[0]); var po = run(r.Sql); if (probe != "") ai.Db.Reset();
                    bool ord = gp[0].Contains("-- ORDERED");
                    verdict = (ord ? go.SequenceEqual(po) : go.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(po.OrderBy(x => x, StringComparer.Ordinal))) ? "PASS" : "FAIL gold=" + go.Count + " got=" + po.Count;
                }
                list.Add(new { verdict, question = q, sql = r.Sql, text = r.Text, ok = r.Ok, error = r.Error, notes = r.Notes, tries = r.Tries, seconds = Math.Round(r.Seconds, 1), output = MainForm.Pretty(r.Output) });
                File.WriteAllText(a[3], new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new { db = ai.Db.Db, warnings = ai.Db.LoadWarnings, schema = ai.Db.SchemaText("", 6500), answers = list }), new UTF8Encoding(false));
            }
            return 0;
        }
        catch (Exception x) { File.WriteAllText(a[3], x.ToString()); return 1; }
        finally { ai.Stop(); }
    }
}
