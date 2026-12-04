// TEXTtoSQL Admin: a second window for the same pendrive, laid out like a classic web database admin page.
// Database tree on the left, tabs on top, a SQL box with line numbers and a Go button, and the result of every
// statement below it. One extra line asks in plain English: the same model and checks as TextToSQL.exe write the
// SQL into the box and run it at once, as if Go had been pressed. The Designer tab turns a scenario into tables.
// Author: Mohammad Ali Nabil. Build: src\build_admin.bat (compiles TextToSQL.cs and this file together).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("TEXTtoSQL Admin by THENABILMAN")]
[assembly: AssemblyDescription("Offline database admin with plain-English questions, by THENABILMAN")]
[assembly: AssemblyProduct("TEXTtoSQL Admin")]
[assembly: AssemblyCompany("THENABILMAN")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Mohammad Ali Nabil. MIT License.")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]

// ------------------------------------------------------------------ look
static class Pm
{
    public static readonly Color Link = Color.FromArgb(35, 90, 129), Text = Color.FromArgb(17, 17, 17), Mute = Color.FromArgb(110, 110, 110);
    public static readonly Color Nav = Color.FromArgb(243, 243, 243), Line = Color.FromArgb(170, 170, 170), Soft = Color.FromArgb(221, 221, 221);
    public static readonly Color Box = Color.FromArgb(250, 250, 250), Foot = Color.FromArgb(226, 226, 226), Echo = Color.FromArgb(240, 240, 240);
    public static readonly Color OkBack = Color.FromArgb(235, 248, 164), OkLine = Color.FromArgb(162, 210, 70);
    public static readonly Color InfoBack = Color.FromArgb(232, 241, 249), InfoLine = Color.FromArgb(104, 160, 206);
    public static readonly Color ErrBack = Color.FromArgb(255, 236, 236), ErrLine = Color.FromArgb(204, 0, 0);
    public static readonly Color Even = Color.FromArgb(223, 223, 223), Marked = Color.FromArgb(255, 204, 153);
    public static readonly Font Sans = new Font("Segoe UI", 9.75f), Bold = new Font("Segoe UI", 9.75f, FontStyle.Bold), Small = new Font("Segoe UI", 8.25f);
    public static readonly Font Mono = new Font("Consolas", 10.5f), MonoSmall = new Font("Consolas", 9.75f);
    public const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
    public static GraphicsPath Round(Rectangle r, int d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }
    public static void Smooth(Control c) { typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(c, true, null); }
    public static int WrapH(string s, Font f, int w) { return TextRenderer.MeasureText(s, f, new Size(Math.Max(20, w), int.MaxValue), Wrap).Height; }
}

// rounded grey button
class PButton : Control
{
    bool hot, down;
    public PButton(string text)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent; Font = Pm.Sans; Cursor = Cursors.Hand; Text = text; Height = 30;
        Width = TextRenderer.MeasureText(text, Font).Width + 30;
    }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Pm.Round(r, Math.Min(Height - 2, 18)))
        {
            Color top = !Enabled ? Color.FromArgb(245, 245, 245) : down ? Color.FromArgb(214, 214, 214) : hot ? Color.White : Color.FromArgb(250, 250, 250);
            Color bot = !Enabled ? Color.FromArgb(232, 232, 232) : down ? Color.FromArgb(235, 235, 235) : hot ? Color.FromArgb(226, 226, 226) : Color.FromArgb(220, 220, 220);
            using (var b = new LinearGradientBrush(r, top, bot, 90f)) g.FillPath(b, path);
            using (var p = new Pen(hot && Enabled ? Color.FromArgb(140, 140, 140) : Pm.Line)) g.DrawPath(p, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Pm.Text : Color.FromArgb(160, 160, 160), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

interface IFit { int HeightFor(int width); }

// a framed group with a legend on its top border and an optional grey footer
class Box : Panel, IFit
{
    public readonly string Legend; public int FootHeight;
    public Box(string legend) { Legend = legend; BackColor = Color.White; Pm.Smooth(this); Font = Pm.Sans; }
    public int Top0 { get { return Legend == null ? 12 : 34; } }
    public int Inner;   // height of the content between the legend and the footer
    public int HeightFor(int w) { return Top0 + Inner + 12 + FootHeight; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        int y0 = Legend == null ? 0 : 12;
        var r = new Rectangle(0, y0, Width - 1, Height - y0 - 1);
        using (var path = Pm.Round(r, 8))
        {
            using (var b = new SolidBrush(Pm.Box)) g.FillPath(b, path);
            if (FootHeight > 0)
            {
                var old = g.Clip; g.SetClip(path, CombineMode.Intersect);
                using (var b = new LinearGradientBrush(new Rectangle(0, Height - FootHeight - 1, Width, FootHeight + 1), Color.FromArgb(238, 238, 238), Pm.Foot, 90f)) g.FillRectangle(b, 0, Height - FootHeight, Width, FootHeight);
                g.Clip = old;
                using (var p = new Pen(Pm.Soft)) g.DrawLine(p, 1, Height - FootHeight, Width - 2, Height - FootHeight);
            }
            using (var p = new Pen(Pm.Line)) g.DrawPath(p, path);
        }
        if (Legend != null)
        {
            int w = TextRenderer.MeasureText(Legend, Pm.Bold).Width + 18;
            var lr = new Rectangle(10, 0, w, 26);
            using (var path = Pm.Round(lr, 6))
            {
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, path);
                using (var p = new Pen(Pm.Line)) g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Legend, Pm.Bold, lr, Pm.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}

// success / notice / error message
class Bar : Control, IFit
{
    public readonly int Kind;   // 0 success, 1 notice, 2 error
    public Bar(int kind, string text)
    {
        Kind = kind; Text = text; Font = Pm.Sans;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }
    public int HeightFor(int w) { return Math.Max(40, Pm.WrapH(Text, Font, w - 52) + 20); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Parent != null ? Parent.BackColor : Color.White);
        Color back = Kind == 0 ? Pm.OkBack : Kind == 1 ? Pm.InfoBack : Pm.ErrBack, line = Kind == 0 ? Pm.OkLine : Kind == 1 ? Pm.InfoLine : Pm.ErrLine;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Pm.Round(r, 6))
        {
            using (var b = new SolidBrush(back)) g.FillPath(b, path);
            using (var p = new Pen(line)) g.DrawPath(p, path);
        }
        int cy = Math.Min(20, Height / 2);
        if (Kind == 0)
            using (var p = new Pen(Color.FromArgb(60, 150, 40), 2.6f)) g.DrawLines(p, new[] { new Point(14, cy), new Point(19, cy + 5), new Point(28, cy - 6) });
        else
        {
            var c = Kind == 1 ? Color.FromArgb(52, 120, 180) : Pm.ErrLine;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, 12, cy - 9, 18, 18);
            TextRenderer.DrawText(g, Kind == 1 ? "i" : "!", Pm.Bold, new Rectangle(12, cy - 9, 18, 18), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(40, 10, Width - 52, Height - 14), Kind == 2 ? Color.FromArgb(150, 0, 0) : Pm.Text, Pm.Wrap);
    }
}

// a plain line of text, or of several controls side by side
class Row : Panel, IFit
{
    public Row() { BackColor = Color.White; Height = 32; }
    public int HeightFor(int w) { int h = 0; foreach (Control c in Controls) h = Math.Max(h, c.Bottom); return Math.Max(h, 8); }
    public T Put<T>(T c, int gap = 8) where T : Control
    {
        int x = 0; foreach (Control k in Controls) x = Math.Max(x, k.Right + gap);
        c.Location = new Point(x, c.Location.Y); Controls.Add(c); return c;
    }
}
class Words : Label, IFit
{
    public Words(string text, Font f, Color c) { Text = text; Font = f; ForeColor = c; AutoSize = false; UseMnemonic = false; BackColor = Color.Transparent; }
    public int HeightFor(int w) { return Pm.WrapH(Text, Font, w) + 4; }
}

// a box holding a paragraph of text that wraps to the box width (the Guide's sections)
class Doc : Box, IFit
{
    readonly Words body;
    public Doc(string legend, string text) : base(legend) { body = new Words(text, Pm.Sans, Pm.Text); body.Location = new Point(16, Top0); Controls.Add(body); }
    public new int HeightFor(int w)
    {
        int h = body.HeightFor(w - 32); body.Size = new Size(w - 32, h); Inner = h;
        return base.HeightFor(w);
    }
}

// ------------------------------------------------------------------ SQL colours
static class Hl
{
    static readonly Regex Tok = new Regex(@"(?<c>--[^\n]*|#[^\n]*|/\*.*?(\*/|$))|(?<s>'(?:[^'\\]|\\.|'')*'?|""(?:[^""\\]|\\.)*""?)|(?<b>`[^`]*`?)|(?<v>@@?\w+)|(?<n>(?<![\w.])\d+(?:\.\d+)?(?![\w.]))|(?<w>[A-Za-z_][A-Za-z0-9_$]*)", RegexOptions.Singleline);
    static readonly HashSet<string> Kw = new HashSet<string>(("ADD ALL ALTER AND ANY AS ASC AUTO_INCREMENT BEFORE AFTER BEGIN BETWEEN BY CALL CASCADE CASE CHECK COLUMN CONSTRAINT CREATE CROSS " +
        "DATABASE DECLARE DEFAULT DELETE DELIMITER DESC DESCRIBE DETERMINISTIC DISTINCT DO DROP EACH ELSE ELSEIF END ENGINE EXISTS EXPLAIN FOR FOREIGN FROM FULL FUNCTION GRANT GROUP " +
        "HAVING IF IN INDEX INNER INSERT INTO IS JOIN KEY LEFT LIKE LIMIT LOOP MODIFY NATURAL NOT NULL OFFSET ON OR ORDER OUT INOUT OUTER OVER PARTITION PRIMARY PROCEDURE REFERENCES " +
        "RENAME REPLACE RETURN RETURNS REVOKE RIGHT ROLE ROW ROWS SELECT SET SHOW SIGNAL SQLSTATE TABLE TABLES TEMPORARY THEN TO TRIGGER TRUNCATE UNION UNIQUE UPDATE USE USER USING VALUES VIEW " +
        "WHEN WHERE WHILE WITH RECURSIVE INT INTEGER BIGINT SMALLINT TINYINT DECIMAL NUMERIC FLOAT DOUBLE CHAR VARCHAR TEXT DATE DATETIME TIMESTAMP TIME YEAR BOOLEAN ENUM BLOB " +
        "COMMIT ROLLBACK START TRANSACTION LEAVE ITERATE REPEAT UNTIL CURSOR FETCH OPEN CLOSE HANDLER CONTINUE EXIT MESSAGE_TEXT INTERVAL DAY MONTH HOUR MINUTE SECOND IDENTIFIED OPTION PRIVILEGES").Split(' '), StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Fn = new HashSet<string>(("AVG COUNT SUM MIN MAX CONCAT CONCAT_WS ROUND FLOOR CEIL CEILING ABS MOD IFNULL COALESCE NULLIF NOW CURDATE CURRENT_DATE CURRENT_TIMESTAMP " +
        "DATEDIFF DATE_ADD DATE_SUB DATE_FORMAT TIMESTAMPDIFF UPPER LOWER LENGTH CHAR_LENGTH SUBSTRING SUBSTR TRIM LTRIM RTRIM REPLACE LOCATE INSTR LEFT RIGHT CAST CONVERT " +
        "RANK DENSE_RANK ROW_NUMBER LAG LEAD NTILE FIRST_VALUE LAST_VALUE GROUP_CONCAT QUOTE IF IIF YEAR MONTH DAY DAYNAME MONTHNAME").Split(' '), StringComparer.OrdinalIgnoreCase);
    public static readonly Color Keyword = Color.FromArgb(119, 0, 136), Func = Color.FromArgb(0, 85, 170), Str = Color.FromArgb(170, 17, 17), Num = Color.FromArgb(17, 102, 68), Comment = Color.FromArgb(170, 85, 0), Name = Color.FromArgb(0, 102, 153);

    public static List<KeyValuePair<Point, Color>> Spans(string s)   // Point = (start, length)
    {
        var res = new List<KeyValuePair<Point, Color>>();
        foreach (Match m in Tok.Matches(s))
        {
            Color c;
            if (m.Groups["c"].Success) c = Comment;
            else if (m.Groups["s"].Success) c = Str;
            else if (m.Groups["b"].Success || m.Groups["v"].Success) c = Name;
            else if (m.Groups["n"].Success) c = Num;
            else
            {
                bool call = m.Index + m.Length < s.Length && s[m.Index + m.Length] == '(';
                if (call && Fn.Contains(m.Value)) c = Func;
                else if (Kw.Contains(m.Value)) c = Keyword;
                else continue;
            }
            res.Add(new KeyValuePair<Point, Color>(new Point(m.Index, m.Length), c));
        }
        return res;
    }

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref Point l);
    const int WM_SETREDRAW = 0x0B, EM_GETSCROLLPOS = 0x400 + 221, EM_SETSCROLLPOS = 0x400 + 222, EM_SETEVENTMASK = 0x400 + 69;

    public static Point ScrollPos(RichTextBox r) { var p = new Point(); if (r.IsHandleCreated) SendMessage(r.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref p); return p; }

    // colour a RichTextBox in place, keeping the caret, the selection and the scroll position
    public static void Paint(RichTextBox r)
    {
        if (!r.IsHandleCreated) return;
        string s = r.Text; var spans = Spans(s);
        var pos = new Point(); SendMessage(r.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref pos);
        int ss = r.SelectionStart, sl = r.SelectionLength;
        SendMessage(r.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        var mask = SendMessage(r.Handle, EM_SETEVENTMASK, IntPtr.Zero, IntPtr.Zero);
        try
        {
            r.SelectAll(); r.SelectionColor = Pm.Text;
            foreach (var sp in spans) { r.Select(sp.Key.X, sp.Key.Y); r.SelectionColor = sp.Value; }
            r.Select(ss, sl);
        }
        finally
        {
            SendMessage(r.Handle, EM_SETEVENTMASK, IntPtr.Zero, mask);
            SendMessage(r.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref pos);
            SendMessage(r.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            r.Invalidate();
        }
    }

    // a light tidy-up: one clause per line and upper-case keywords, strings and comments untouched
    public static string Format(string sql)
    {
        if (Regex.IsMatch(sql, @"\b(DELIMITER|BEGIN|PROCEDURE|TRIGGER|FUNCTION)\b", RegexOptions.IgnoreCase)) return sql;   // leave routines as written
        var parts = new List<string>(); int last = 0;
        foreach (Match m in Regex.Matches(sql, @"'(?:[^'\\]|\\.|'')*'|""(?:[^""\\]|\\.)*""|`[^`]*`|--[^\n]*|/\*.*?\*/", RegexOptions.Singleline))
        {
            parts.Add(Code(sql.Substring(last, m.Index - last))); parts.Add(m.Value.StartsWith("--") ? m.Value + "\n" : m.Value); last = m.Index + m.Length;
        }
        parts.Add(Code(sql.Substring(last)));
        var s = string.Join("", parts);
        s = Regex.Replace(s, @"[ \t]*;[ \t]*", ";\n");
        s = Regex.Replace(s, @"\n[ \t]*\n+", "\n");
        return s.Trim();
    }
    static string Code(string s)
    {
        s = Regex.Replace(s, @"\s+", " ");
        s = Regex.Replace(s, @"[A-Za-z_][A-Za-z0-9_]*", m => Kw.Contains(m.Value) || Fn.Contains(m.Value) ? m.Value.ToUpperInvariant() : m.Value);
        s = Regex.Replace(s, @"\s*\b(FROM|WHERE|GROUP BY|HAVING|ORDER BY|LIMIT|UNION( ALL)?|VALUES|SET|(?:(?:LEFT|RIGHT|INNER|CROSS|FULL)(?: OUTER)? )?JOIN)\b", "\n$1");
        return s;
    }
}

// ------------------------------------------------------------------ SQL box with line numbers
// the SQL editor: the mouse wheel scrolls its text while it can, then the page
class Editor : RichTextBox
{
    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x020A) { base.WndProc(ref m); return; }
        // the box scrolls itself while it has room that way; at its top or bottom the page scrolls instead
        // (decided before the box sees the message, so small touchpad steps that do not move it yet stay here)
        int delta = (short)((long)m.WParam >> 16);
        if (CanScroll(delta))
        {
            // 4 lines per wheel notch (Windows' own is 3); small touchpad steps add up until a line is due
            acc += delta; int lines = acc / 30; acc -= lines * 30;
            if (lines != 0) { SendMessage(Handle, 0xB6, IntPtr.Zero, (IntPtr)(-lines)); OnVScroll(EventArgs.Empty); }   // EM_LINESCROLL
            return;
        }
        acc = 0;
        var p = Page.Of(this); if (p != null) p.Wheel(delta); else base.WndProc(ref m);
    }
    int acc;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    struct SCROLLINFO { public int cbSize, fMask, nMin, nMax, nPage, nPos, nTrackPos; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetScrollInfo(IntPtr h, int bar, ref SCROLLINFO si);
    bool CanScroll(int delta)
    {
        var si = new SCROLLINFO(); si.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(si); si.fMask = 0x17;   // SIF_ALL
        if (!IsHandleCreated || !GetScrollInfo(Handle, 1, ref si) || si.nPage == 0 || si.nMax - si.nMin + 1 <= si.nPage) return false;
        return delta > 0 ? si.nPos > si.nMin : si.nPos + si.nPage <= si.nMax;
    }
}

class SqlBox : Panel
{
    public readonly RichTextBox T = new Editor();
    readonly Panel gutter = new Panel();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 250 };
    readonly Stack<Tuple<string, int>> undo = new Stack<Tuple<string, int>>(), redo = new Stack<Tuple<string, int>>();
    Tuple<string, int> prev = Tuple.Create("", 0); DateTime lastEdit = DateTime.MinValue; bool quiet;
    public event Action Run;

    public SqlBox()
    {
        BackColor = Color.White; Padding = new Padding(1); Pm.Smooth(this);
        T.BorderStyle = BorderStyle.None; T.Font = Pm.Mono; T.WordWrap = false; T.ScrollBars = RichTextBoxScrollBars.Both; T.AcceptsTab = true;
        T.DetectUrls = false; T.HideSelection = false; T.Dock = DockStyle.Fill; T.ForeColor = Pm.Text;
        gutter.Dock = DockStyle.Left; gutter.Width = 46; gutter.BackColor = Color.FromArgb(247, 247, 247); Pm.Smooth(gutter);
        Controls.Add(T); Controls.Add(gutter); T.BringToFront();
        gutter.Paint += PaintGutter; gutter.Click += (s, e) => T.Focus();
        T.VScroll += (s, e) => gutter.Invalidate();
        T.Resize += (s, e) => gutter.Invalidate();
        T.TextChanged += (s, e) =>
        {
            gutter.Invalidate();
            if (quiet) return;
            var now = Tuple.Create(T.Text, T.SelectionStart);
            if ((DateTime.Now - lastEdit).TotalMilliseconds > 700 || undo.Count == 0) { undo.Push(prev); redo.Clear(); }
            prev = now; lastEdit = DateTime.Now;
            tick.Stop(); tick.Start();
        };
        tick.Tick += (s, e) => { tick.Stop(); Hl.Paint(T); };
        T.KeyDown += OnKeys;
    }
    protected override void OnPaint(PaintEventArgs e) { using (var p = new Pen(Pm.Line)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }

    public override string Text
    {
        get { return T.Text; }
        set { Set(value ?? "", (value ?? "").Length, true); }
    }
    void Set(string s, int caret, bool remember)
    {
        if (remember && s != T.Text) { undo.Push(Tuple.Create(T.Text, T.SelectionStart)); redo.Clear(); lastEdit = DateTime.MinValue; }
        quiet = true; T.Text = s; T.SelectionStart = Math.Min(caret, s.Length); T.SelectionLength = 0; quiet = false;
        prev = Tuple.Create(s, T.SelectionStart); Hl.Paint(T); gutter.Invalidate();
    }
    public void Append(string s) { quiet = true; T.AppendText(s); quiet = false; prev = Tuple.Create(T.Text, T.TextLength); tick.Stop(); tick.Start(); }

    void OnKeys(object sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == System.Windows.Forms.Keys.Enter) { e.SuppressKeyPress = true; if (Run != null) Run(); return; }
        if (e.Control && !e.Shift && e.KeyCode == System.Windows.Forms.Keys.Z)
        {
            e.SuppressKeyPress = true;
            if (undo.Count > 0) { redo.Push(Tuple.Create(T.Text, T.SelectionStart)); var u = undo.Pop(); Set(u.Item1, u.Item2, false); }
            return;
        }
        if (e.Control && (e.KeyCode == System.Windows.Forms.Keys.Y || (e.Shift && e.KeyCode == System.Windows.Forms.Keys.Z)))
        {
            e.SuppressKeyPress = true;
            if (redo.Count > 0) { undo.Push(Tuple.Create(T.Text, T.SelectionStart)); var r = redo.Pop(); Set(r.Item1, r.Item2, false); }
            return;
        }
        if ((e.Control && e.KeyCode == System.Windows.Forms.Keys.V) || (e.Shift && e.KeyCode == System.Windows.Forms.Keys.Insert))
        {   // paste as plain text
            e.SuppressKeyPress = true;
            if (Clipboard.ContainsText()) T.SelectedText = Clipboard.GetText().Replace("\r\n", "\n");
            return;
        }
        if (e.KeyCode == System.Windows.Forms.Keys.Tab && !e.Control) { e.SuppressKeyPress = true; T.SelectedText = "    "; }
    }

    void PaintGutter(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var p = new Pen(Color.FromArgb(225, 225, 225))) g.DrawLine(p, gutter.Width - 1, 0, gutter.Width - 1, gutter.Height);
        string s = T.Text; int lines = 1; foreach (char ch in s) if (ch == '\n') lines++;
        int first = T.GetLineFromCharIndex(T.GetCharIndexFromPosition(new Point(1, 1)));
        int lh = TextRenderer.MeasureText("0", T.Font).Height;
        for (int i = Math.Max(0, first); i < lines; i++)
        {
            int ci = T.GetFirstCharIndexFromLine(i); if (ci < 0) break;
            int y = ci >= s.Length && s.Length > 0 ? T.GetPositionFromCharIndex(s.Length - 1).Y + lh : T.GetPositionFromCharIndex(ci).Y;
            if (y > gutter.Height) break;
            TextRenderer.DrawText(g, (i + 1).ToString(), Pm.MonoSmall, new Rectangle(0, y + 1, gutter.Width - 9, lh), Color.FromArgb(150, 150, 150), TextFormatFlags.Right | TextFormatFlags.NoPadding);
        }
    }
}

// a statement shown back, coloured, in a grey strip
class Echo : RichTextBox, IFit
{
    int h = 24;
    public Echo(string sql)
    {
        BorderStyle = BorderStyle.None; ReadOnly = true; BackColor = Pm.Echo; Font = Pm.MonoSmall; WordWrap = true; ScrollBars = RichTextBoxScrollBars.None;
        DetectUrls = false; TabStop = false; Cursor = Cursors.IBeam; Text = sql;
        ContentsResized += (s, e) => { int nh = e.NewRectangle.Height + 2; if (nh != h) { h = nh; var p = Parent as Page; if (p != null) p.Relayout(); } };
        HandleCreated += (s, e) => Hl.Paint(this);
    }
    public int HeightFor(int w) { return h; }
    // the box never scrolls itself (it is as tall as its text), so the mouse wheel scrolls the page
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x020A) { var p = Page.Of(this); if (p != null) { p.Wheel((short)((long)m.WParam >> 16)); return; } }
        base.WndProc(ref m);
    }
}

// result rows
class RGrid : DataGridView, IFit
{
    int full;
    public RGrid(Block b, bool numberRows)
    {
        Pm.Smooth(this);
        BorderStyle = BorderStyle.None; BackgroundColor = Color.White; GridColor = Color.White; CellBorderStyle = DataGridViewCellBorderStyle.SingleVertical;
        RowHeadersVisible = false; AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = false; ReadOnly = true; MultiSelect = true;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect; EnableHeadersVisualStyles = false; ScrollBars = ScrollBars.Horizontal;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single; ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; ColumnHeadersHeight = 30;
        RowTemplate.Height = 25; Font = Pm.Sans; StandardTab = true;
        ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(236, 236, 236); ColumnHeadersDefaultCellStyle.ForeColor = Pm.Link; ColumnHeadersDefaultCellStyle.Font = Pm.Bold;
        ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(236, 236, 236); ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        DefaultCellStyle.BackColor = Color.White; DefaultCellStyle.ForeColor = Pm.Text; DefaultCellStyle.SelectionBackColor = Pm.Marked; DefaultCellStyle.SelectionForeColor = Pm.Text;
        DefaultCellStyle.Padding = new Padding(4, 0, 4, 0); DefaultCellStyle.NullValue = "NULL"; DefaultCellStyle.FormatProvider = CultureInfo.InvariantCulture;
        AlternatingRowsDefaultCellStyle.BackColor = Pm.Even; AlternatingRowsDefaultCellStyle.SelectionBackColor = Pm.Marked;
        var widths = new List<int>();
        for (int c = 0; c < b.Cols.Count; c++)
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = b.Cols[c], Name = "c" + c, SortMode = DataGridViewColumnSortMode.Automatic, ValueType = b.Num[c] ? typeof(decimal) : typeof(string) };
            if (b.Num[c]) col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            Columns.Add(col);
            int w = TextRenderer.MeasureText(b.Cols[c], Pm.Bold).Width + 30;
            foreach (var r in b.Rows.Take(300)) if (r[c] != null) w = Math.Max(w, TextRenderer.MeasureText(r[c], Pm.Sans).Width + 16);
            widths.Add(Math.Min(w, 420));
        }
        for (int c = 0; c < widths.Count; c++) Columns[c].Width = widths[c];
        foreach (var r in b.Rows)
        {
            var vals = new object[r.Length];
            for (int c = 0; c < r.Length && c < b.Cols.Count; c++)
            {
                decimal d;
                if (r[c] == null) vals[c] = null;
                else if (b.Num[c] && decimal.TryParse(r[c], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) vals[c] = d;
                else vals[c] = r[c];
            }
            Rows.Add(vals);
        }
        CellFormatting += (s, e) => { if (e.Value == null || e.Value is DBNull) { e.CellStyle.Font = new Font(Pm.Sans, FontStyle.Italic); e.CellStyle.ForeColor = Color.FromArgb(140, 140, 140); } };
        full = widths.Sum() + 2;
        ClearSelection();
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ClearSelection(); }
    public int HeightFor(int w)
    {
        Width = Math.Min(w, full);
        return ColumnHeadersHeight + Rows.Count * RowTemplate.Height + (full > w ? SystemInformation.HorizontalScrollBarHeight : 0) + 2;
    }
    protected override void OnMouseWheel(MouseEventArgs e) { var p = Parent as Page; if (p != null) p.Wheel(e.Delta); }
    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); using (var p = new Pen(Pm.Soft)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }

    public string Tsv()
    {
        var sb = new StringBuilder(string.Join("\t", Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText)) + "\r\n");
        foreach (DataGridViewRow r in Rows) sb.Append(string.Join("\t", r.Cells.Cast<DataGridViewCell>().Select(c => Show(c.Value)))).Append("\r\n");
        return sb.ToString();
    }
    public string Csv()
    {
        Func<string, string> q = v => v == null ? "" : Regex.IsMatch(v, "[\",\r\n]") ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        var sb = new StringBuilder(string.Join(",", Columns.Cast<DataGridViewColumn>().Select(c => q(c.HeaderText))) + "\r\n");
        foreach (DataGridViewRow r in Rows) sb.Append(string.Join(",", r.Cells.Cast<DataGridViewCell>().Select(c => c.Value == null ? "NULL" : q(Show(c.Value))))).Append("\r\n");
        return sb.ToString();
    }
    static string Show(object v) { return v == null ? "NULL" : v is decimal ? ((decimal)v).ToString(CultureInfo.InvariantCulture) : v.ToString(); }
}

// the scrolling right-hand page: controls stacked top to bottom
class Page : Panel
{
    const int Pad = 14, Gap = 10;
    readonly List<Control> items = new List<Control>(); readonly HashSet<Control> stretch = new HashSet<Control>(), keep = new HashSet<Control>();
    bool busy;
    public Page() { AutoScroll = true; BackColor = Color.White; Pm.Smooth(this); }
    public void Keep(Control c) { keep.Add(c); }
    // detach the long-lived controls (the SQL box and its options) before their parent is thrown away
    void Free(Control c)
    {
        foreach (var k in keep) if (k != c && k.Parent != null && Inside(k, c)) k.Parent.Controls.Remove(k);
        if (!keep.Contains(c)) c.Dispose();
    }
    static bool Inside(Control k, Control c) { for (var p = k.Parent; p != null; p = p.Parent) if (p == c) return true; return false; }
    public void Clear()
    {
        SuspendLayout();
        foreach (var c in items) { Controls.Remove(c); Free(c); }
        items.Clear(); stretch.Clear(); AutoScrollPosition = Point.Empty; AutoScrollMinSize = Size.Empty;
        ResumeLayout(false);
    }
    public T Add<T>(T c, bool wide = true) where T : Control
    {
        items.Add(c); if (wide) stretch.Add(c); Controls.Add(c); Relayout(); return c;
    }
    public T Insert<T>(int index, T c) where T : Control { items.Insert(Math.Min(index, items.Count), c); stretch.Add(c); Controls.Add(c); Relayout(); return c; }
    public void Remove(Control c) { if (!items.Remove(c)) return; Controls.Remove(c); stretch.Remove(c); Free(c); Relayout(); }
    public void RemoveAfter(Control c)
    {
        int i = items.IndexOf(c); if (i < 0) return;
        foreach (var x in items.Skip(i + 1).ToList()) { items.Remove(x); Controls.Remove(x); stretch.Remove(x); Free(x); }
        Relayout();
    }
    public void Relayout()
    {
        if (busy) return; busy = true;
        try
        {
            int w = Math.Max(200, Width - SystemInformation.VerticalScrollBarWidth - 2 * Pad - 2);
            int y = Pad + AutoScrollPosition.Y;
            foreach (var c in items)
            {
                if (stretch.Contains(c)) c.Width = w;
                var f = c as IFit; int h = f != null ? f.HeightFor(stretch.Contains(c) ? w : Math.Min(c.Width, w)) : c.Height;
                if (f is RGrid) h = f.HeightFor(w);
                c.SetBounds(Pad, y, c.Width, h);
                y += h + Gap;
            }
            AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y + Pad);
        }
        finally { busy = false; }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }
    public static Page Of(Control c) { while (c != null && !(c is Page)) c = c.Parent; return c as Page; }
    public void Wheel(int delta) { AutoScrollPosition = new Point(0, Math.Max(0, -AutoScrollPosition.Y - delta)); }
    public void ScrollTo(Control c) { AutoScrollPosition = new Point(0, Math.Max(0, c.Top - AutoScrollPosition.Y - Pad)); }
}

// grey path bar: Server » Database » Table
class Crumbs : Control
{
    public string Db = "", Table = "";
    public Crumbs() { Height = 30; Font = Pm.Sans; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var b = new LinearGradientBrush(ClientRectangle, Color.FromArgb(136, 136, 136), Color.FromArgb(102, 102, 102), 90f)) g.FillRectangle(b, ClientRectangle);
        var parts = new List<string> { "Server: localhost (built-in MariaDB)" };
        if (Db != "") parts.Add("Database: " + Db);
        if (Table != "") parts.Add("Table: " + Table);
        TextRenderer.DrawText(g, string.Join("   »   ", parts), Font, new Rectangle(12, 0, Width - 24, Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

// the tab row
class Tabs : Control
{
    List<string> items = new List<string>(); int active, hot = -1; List<Rectangle> rects = new List<Rectangle>();
    public event Action<string> Picked;
    public Tabs() { Height = 42; Font = Pm.Bold; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
    public string Active { get { return active < items.Count ? items[active] : ""; } }
    public void Set(IEnumerable<string> list, string pick) { items = list.ToList(); active = Math.Max(0, items.IndexOf(pick)); Invalidate(); }
    public void Show(string name) { int i = items.IndexOf(name); if (i >= 0) { active = i; Invalidate(); } }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new LinearGradientBrush(ClientRectangle, Color.White, Color.FromArgb(220, 220, 220), 90f)) g.FillRectangle(b, ClientRectangle);
        rects.Clear(); int x = 8;
        for (int i = 0; i < items.Count; i++)
        {
            int w = TextRenderer.MeasureText(items[i], Font).Width + 30;
            var r = new Rectangle(x, 6, w, Height - 6); rects.Add(r);
            if (i == active)
                using (var path = Pm.Round(new Rectangle(r.X, r.Y, r.Width, r.Height + 10), 8))
                {
                    using (var b = new SolidBrush(Color.White)) g.FillPath(b, path);
                    using (var p = new Pen(Pm.Line)) g.DrawPath(p, path);
                }
            else if (i == hot)
                using (var path = Pm.Round(new Rectangle(r.X, r.Y, r.Width, r.Height + 10), 8))
                using (var b = new SolidBrush(Color.FromArgb(120, 255, 255, 255))) g.FillPath(b, path);
            TextRenderer.DrawText(g, items[i], Font, r, i == active ? Pm.Text : Pm.Link, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            x += w + 2;
        }
        using (var p = new Pen(Pm.Line)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        if (active < rects.Count) using (var p = new Pen(Color.White)) g.DrawLine(p, rects[active].X + 1, Height - 1, rects[active].Right - 1, Height - 1);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = rects.FindIndex(r => r.Contains(e.Location)); if (h != hot) { hot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        int i = rects.FindIndex(r => r.Contains(e.Location));
        if (i >= 0) { active = i; Invalidate(); if (Picked != null) Picked(items[i]); }
        base.OnMouseClick(e);
    }
}

// product name in the top-left corner
class Brandmark : Control
{
    static readonly Font Name1 = new Font("Segoe UI Semibold", 17f), Name2 = new Font("Segoe UI", 17f), Sig = new Font("Segoe UI", 8.25f);
    public Brandmark() { Height = 62; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Pm.Nav);
        const int logo = 38, gap = 9;
        int w1 = TextRenderer.MeasureText(g, Brand.Name, Name1, Size.Empty, TextFormatFlags.NoPadding).Width;
        int w2 = TextRenderer.MeasureText(g, " Admin", Name2, Size.Empty, TextFormatFlags.NoPadding).Width;
        int x = Math.Max(8, (Width - logo - gap - w1 - w2) / 2);
        Logo.Draw(g, x, 10, logo);
        int tx = x + logo + gap;
        TextRenderer.DrawText(g, Brand.Name, Name1, new Point(tx, 4), Pm.Link, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, " Admin", Name2, new Point(tx + w1, 4), Color.FromArgb(120, 120, 120), TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "by " + Brand.Author, Sig, new Rectangle(tx, 37, w1 + w2, 16), Color.FromArgb(150, 150, 150), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }
}

// the app's logo: a white database with a speech-bubble tail on an orange tile (also drawn by make_admin_icon.ps1)
static class Logo
{
    public static void Draw(Graphics g, float x, float y, float s)
    {
        var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        Color orange = Color.FromArgb(251, 123, 36), edge = Color.FromArgb(222, 96, 16);
        float d = Math.Max(4, s * 0.36f);
        using (var p = new GraphicsPath())
        {
            p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + s - d, y, d, d, 270, 90);
            p.AddArc(x + s - d, y + s - d, d, d, 0, 90); p.AddArc(x, y + s - d, d, d, 90, 90); p.CloseFigure();
            using (var b = new LinearGradientBrush(new PointF(x, y - 1), new PointF(x, y + s + 1), orange, edge)) g.FillPath(b, p);
        }
        float w = s * 0.52f, h = s * 0.56f, cx = x + (s - w) / 2, cy = y + s * 0.18f, eh = h * 0.26f;
        using (var wb = new SolidBrush(Color.White))
        using (var pen = new Pen(orange, Math.Max(1f, s * 0.035f)))
        {
            g.FillRectangle(wb, cx, cy + eh / 2, w, h - eh);
            g.FillEllipse(wb, cx, cy + h - eh, w, eh);
            g.FillEllipse(wb, cx, cy, w, eh);
            g.DrawArc(pen, cx, cy + h * 0.30f, w, eh, 0, 180);
            g.DrawArc(pen, cx, cy + h * 0.55f, w, eh, 0, 180);
            g.FillPolygon(wb, new[] { new PointF(cx + w * 0.62f, cy + h - eh * 0.2f), new PointF(cx + w * 0.95f, y + s * 0.90f), new PointF(cx + w * 0.92f, cy + h - eh * 0.5f) });
        }
        g.SmoothingMode = old;
    }
}

// ------------------------------------------------------------------ running statements
class Stmt
{
    public string Sql = "", Error = "", Time = "", Info = "";
    public List<Block> Tables = new List<Block>(); public List<string> Lines = new List<string>();
    public bool Empty;

    // mysql -t -vvv: each statement is echoed between lines of dashes, then its tables and "N rows in set (0.01 sec)"
    public static List<Stmt> Parse(string output, string error)
    {
        var list = new List<Stmt>(); Stmt cur = null;
        var lines = (output ?? "").Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i] == "--------------")
            {
                var sb = new StringBuilder(); i++;
                while (i < lines.Length && lines[i] != "--------------") { sb.Append(lines[i]).Append('\n'); i++; }
                cur = new Stmt { Sql = sb.ToString().Trim() }; list.Add(cur); continue;
            }
            if (cur != null && lines[i] != "Bye") cur.Lines.Add(lines[i]);
        }
        foreach (var s in list) s.Finish();
        // errors arrive in order; each belongs to the next echoed statement that printed no result
        var errs = Regex.Matches(error ?? "", @"^ERROR (\d+) \(\w+\)(?: at line \d+)?: (.*)$", RegexOptions.Multiline).Cast<Match>()
            .Select(m => "#" + m.Groups[1].Value + " - " + m.Groups[2].Value.Trim()).ToList();
        if (errs.Count == 0 && (error ?? "").Trim() != "") errs.Add(error.Trim());
        var silent = list.Where(s => s.Tables.Count == 0 && s.Info == "" && !s.Empty).ToList();
        if (errs.Count == 1 && silent.Count > 0) silent[silent.Count - 1].Error = errs[0];   // stopped at the first error: the last statement
        else for (int k = 0; k < errs.Count; k++)
        {
            if (k < silent.Count) silent[k].Error = errs[k]; else list.Add(new Stmt { Error = errs[k] });
        }
        return list;
    }
    void Finish()
    {
        foreach (var b in Block.Parse(Lines))
        {
            if (b.Cols != null) { Tables.Add(b); continue; }
            foreach (var l in b.Lines.Where(x => x.Trim() != ""))
            {
                var t = Regex.Match(l, @"\((\d+(?:\.\d+)?) sec\)"); if (t.Success) Time = t.Groups[1].Value;
                if (l.StartsWith("Empty set")) Empty = true;
                else if (Regex.IsMatch(l, @"^\d+ rows? in set")) { }
                else if (l.StartsWith("Query OK")) Info = Regex.Replace(l, @"^Query OK, |\s*\(\d+(\.\d+)? sec\)", "");
                else Info += (Info == "" ? "" : "\n") + l.Trim();
            }
        }
    }
}

// ------------------------------------------------------------------ the window
class AdminForm : Form
{
    readonly Assistant ai = new Assistant();
    readonly Brandmark mark = new Brandmark();
    readonly TreeView tree = new TreeView();
    readonly Label status = new Label();
    readonly Crumbs crumbs = new Crumbs();
    readonly Tabs tabs = new Tabs();
    readonly Page page = new Page();
    readonly SqlBox sql = new SqlBox();
    readonly TextBox ask = new TextBox(), delim = new TextBox();
    readonly CheckBox again = new CheckBox(), rollback = new CheckBox(), fkeys = new CheckBox();
    PButton go, write;
    Bar aiNote;
    volatile bool dbReady, aiReady; bool busy; string aiState = "loading the model...", file, table = "";
    int browseOffset, browseSize = 25;
    static readonly string Settings = Paths.At("admin_settings.txt");

    public AdminForm(string start)
    {
        Text = "TEXTtoSQL Admin"; Font = Pm.Sans; BackColor = Color.White; StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        var wa = Screen.PrimaryScreen.WorkingArea; Size = new Size(Math.Min(1400, wa.Width - 40), Math.Min(900, wa.Height - 40)); MinimumSize = new Size(900, 600);
        KeyPreview = true;

        // left: name, buttons, tree, status
        var left = new Panel { Dock = DockStyle.Left, Width = 270, BackColor = Pm.Nav };
        mark.Dock = DockStyle.Top;
        var buttons = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Pm.Nav };
        var open = new PButton("Open .sql..."); open.Location = new Point(12, 6); open.Click += (s, e) => OpenDialog();
        var reset = new PButton("Reset"); reset.Location = new Point(open.Right + 8, 6); reset.Click += (s, e) => ResetDb();
        buttons.Controls.Add(open); buttons.Controls.Add(reset);
        tree.Dock = DockStyle.Fill; tree.BorderStyle = BorderStyle.None; tree.BackColor = Pm.Nav; tree.Font = Pm.Sans; tree.ItemHeight = 24;
        tree.ShowLines = true; tree.HideSelection = false; tree.FullRowSelect = false; tree.Indent = 18; tree.ImageList = Icons();
        // a newly selected node opens from AfterSelect (mouse or keyboard); a click on the node that is already selected opens it again
        bool fresh = false;
        tree.AfterSelect += (s, e) => { if (e.Action == TreeViewAction.ByMouse || e.Action == TreeViewAction.ByKeyboard) { fresh = e.Action == TreeViewAction.ByMouse; Pick(e.Node); } };
        tree.NodeMouseClick += (s, e) => { bool was = fresh; fresh = false; if (!was && e.Button == MouseButtons.Left && e.Node == tree.SelectedNode && e.X >= e.Node.Bounds.Left - 20) Pick(e.Node); };
        tree.BeforeExpand += (s, e) => Columns(e.Node);
        status.Dock = DockStyle.Bottom; status.Height = 46; status.Padding = new Padding(12, 4, 8, 4); status.ForeColor = Pm.Mute; status.Font = Pm.Small; status.UseMnemonic = false;
        left.Controls.Add(tree); left.Controls.Add(status); left.Controls.Add(buttons); left.Controls.Add(mark);
        var edge = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Pm.Line };

        // right: path, tabs, page
        var right = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        crumbs.Dock = DockStyle.Top; tabs.Dock = DockStyle.Top; page.Dock = DockStyle.Fill;
        right.Controls.Add(page); right.Controls.Add(tabs); right.Controls.Add(crumbs);
        tabs.Picked += t => ShowTab(t);
        Controls.Add(right); Controls.Add(edge); Controls.Add(left);

        // the SQL tab's parts live for the whole session
        sql.Height = 210; sql.Run += () => Go();
        // several lines, so a pasted question keeps all of it; Enter asks, Shift+Enter starts a new line
        ask.Font = new Font("Segoe UI", 11f); ask.BorderStyle = BorderStyle.FixedSingle;
        ask.Multiline = true; ask.AcceptsReturn = true; ask.WordWrap = true; ask.ScrollBars = ScrollBars.Vertical; ask.Height = 86;
        ask.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Write(); } };
        delim.Text = ";"; delim.Width = 60; delim.Font = Pm.Mono;
        again.Text = "Show this query here again"; again.Checked = true; again.AutoSize = true;
        rollback.Text = "Rollback when finished"; rollback.AutoSize = true;
        fkeys.Text = "Enable foreign key checks"; fkeys.Checked = true; fkeys.AutoSize = true;

        file = start;   // only a file given on the command line opens by itself; otherwise the start page shows
        Status();
        ShowTab("");
        Shown += (s, e) => new Thread(Boot) { IsBackground = true }.Start();
    }

    // ---------------------------------------------------------------- start-up
    void Boot()
    {
        try
        {
            ai.Db.Start(); dbReady = true;
            if (file != null) { try { lock (ai) ai.Open(file); Later(AfterOpen); } catch (Exception x) { var f = file; file = null; Later(() => { ShowTab(""); Message(2, "Could not open " + Path.GetFileName(f) + ": " + x.Message); }); } }
            else Later(() => ShowTab(""));   // the start page offers Open .sql file and Design from scenario
        }
        catch (Exception x) { Later(() => { page.Clear(); page.Add(new Bar(2, "The built-in database could not start. " + x.Message)); }); return; }
        try { ai.Llm.Start(); lock (ai) ai.Warm(); aiReady = true; aiState = "ready"; }
        catch (Exception x) { aiState = "not available (" + x.Message.Split('\n')[0] + "). SQL still works."; }
        Later(() => { Enable(); if (aiHint != null && !aiHint.IsDisposed) aiHint.Text = AiHint(); if (tabs.Active == "Designer") ShowTab("Designer"); });
    }
    void Later(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
    void Bg(Action work, Action done)
    {
        busy = true; Enable();
        var t = new Thread(() =>
        {
            Exception err = null;
            try { work(); } catch (Exception x) { err = x; }
            Later(() => { busy = false; Enable(); if (err != null) Message(2, err.Message); else done(); });
        }) { IsBackground = true };
        t.Start();
    }
    void Enable() { if (go != null && !go.IsDisposed) go.Enabled = !busy; if (write != null && !write.IsDisposed) write.Enabled = !busy && aiReady; if (designB != null && !designB.IsDisposed) designB.Enabled = !busy && aiReady; UseWaitCursor = busy; Status(); }
    void Status()
    {
        status.Text = (dbReady ? (file != null ? "Database: " + Path.GetFileName(file) : "Database: ready, no file open") : "Database: starting...") +
            "\nAI: " + aiState + (busy ? "\nWorking..." : "");
    }
    protected override void OnFormClosing(FormClosingEventArgs e) { ai.Stop(); base.OnFormClosing(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.O) { e.Handled = true; OpenDialog(); }
        else if (e.KeyCode == Keys.F5) { e.Handled = true; ShowTab(tabs.Active); }
        else if (e.KeyCode == Keys.F1) { e.Handled = true; ShowTab("Guide"); }
        base.OnKeyDown(e);
    }

    // ---------------------------------------------------------------- database file
    void OpenDialog()
    {
        if (busy || !dbReady) return;
        using (var d = new OpenFileDialog { Filter = "SQL files (*.sql)|*.sql|All files|*.*", Title = "Open a database (.sql)" })
        {
            try { var l = File.ReadAllLines(Settings).FirstOrDefault(x => x.StartsWith("last=")); if (l != null && Directory.Exists(Path.GetDirectoryName(l.Substring(5)))) d.InitialDirectory = Path.GetDirectoryName(l.Substring(5)); } catch { }
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string f = d.FileName;
            Bg(() => { lock (ai) ai.Open(f); if (aiReady) lock (ai) ai.Warm(); }, () => { file = f; try { File.WriteAllText(Settings, "last=" + f + "\n"); } catch { } AfterOpen(); });
        }
    }
    void AfterOpen()
    {
        table = ""; BuildTree(); Status();
        var t = string.IsNullOrEmpty(ai.Db.LoadWarnings) ? null : Regex.Match(ai.Db.LoadWarnings, @"ERROR[^\n]*").Value;
        ShowTab("SQL");
        if (!string.IsNullOrEmpty(t)) Message(1, "Loaded with a warning from the file: " + t);
    }
    void ResetDb()
    {
        if (busy || file == null) return;
        if (MessageBox.Show(this, "Reload " + Path.GetFileName(file) + " and undo every change made in this session?", "Reset", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        Bg(() => ai.ResetDb(), () => { BuildTree(); ShowTab(tabs.Active); Message(0, "The database was reloaded from " + Path.GetFileName(file) + "."); });
    }

    // ---------------------------------------------------------------- tree
    static ImageList Icons()
    {
        var il = new ImageList { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };
        Func<Action<Graphics>, Bitmap> make = draw => { var b = new Bitmap(16, 16); using (var g = Graphics.FromImage(b)) { g.SmoothingMode = SmoothingMode.AntiAlias; draw(g); } return b; };
        il.Images.Add("db", make(g =>
        {
            using (var b = new SolidBrush(Color.FromArgb(150, 150, 160))) { g.FillRectangle(b, 2, 4, 12, 9); g.FillEllipse(b, 2, 10, 12, 5); }
            using (var b = new SolidBrush(Color.FromArgb(200, 200, 210))) g.FillEllipse(b, 2, 1, 12, 6);
            using (var p = new Pen(Color.FromArgb(90, 90, 100))) { g.DrawEllipse(p, 2, 1, 12, 6); g.DrawLine(p, 2, 4, 2, 12); g.DrawLine(p, 14, 4, 14, 12); g.DrawArc(p, 2, 10, 12, 5, 0, 180); }
        }));
        il.Images.Add("table", make(g =>
        {
            using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 1, 2, 14, 12);
            using (var b = new SolidBrush(Color.FromArgb(92, 140, 190))) g.FillRectangle(b, 1, 2, 14, 4);
            using (var p = new Pen(Color.FromArgb(70, 110, 150))) { g.DrawRectangle(p, 1, 2, 14, 12); g.DrawLine(p, 1, 9, 15, 9); g.DrawLine(p, 6, 6, 6, 14); g.DrawLine(p, 11, 6, 11, 14); }
        }));
        il.Images.Add("view", make(g =>
        {
            using (var p = new Pen(Color.FromArgb(70, 110, 150), 1.4f)) g.DrawEllipse(p, 1, 4, 14, 8);
            using (var b = new SolidBrush(Color.FromArgb(70, 110, 150))) g.FillEllipse(b, 5, 5, 6, 6);
        }));
        il.Images.Add("col", make(g => { using (var b = new SolidBrush(Color.FromArgb(140, 140, 140))) g.FillRectangle(b, 5, 6, 6, 5); }));
        il.Images.Add("key", make(g =>
        {
            using (var p = new Pen(Color.FromArgb(200, 150, 20), 2f)) { g.DrawEllipse(p, 1, 4, 6, 6); g.DrawLine(p, 7, 7, 15, 7); g.DrawLine(p, 12, 7, 12, 11); g.DrawLine(p, 15, 7, 15, 10); }
        }));
        return il;
    }
    void BuildTree()
    {
        tree.BeginUpdate(); tree.Nodes.Clear();
        if (ai.Db.Db != "")
        {
            var root = tree.Nodes.Add("db", ai.Db.Db, "db", "db"); root.NodeFont = Pm.Bold; root.Text = ai.Db.Db;
            foreach (var t in ai.Db.Tables)
            {
                var n = root.Nodes.Add(t.Name, t.Name, t.IsView ? "view" : "table", t.IsView ? "view" : "table"); n.Tag = t;
                n.Nodes.Add("...");
            }
            root.Expand();
            var sel = table != "" ? root.Nodes.Cast<TreeNode>().FirstOrDefault(x => x.Text.Equals(table, StringComparison.OrdinalIgnoreCase)) : root;
            tree.SelectedNode = sel ?? root;
        }
        tree.EndUpdate();
    }
    void Columns(TreeNode n)
    {
        var t = n.Tag as Table; if (t == null || n.Nodes.Count != 1 || n.Nodes[0].Text != "...") return;
        n.Nodes.Clear();
        foreach (var c in t.Cols) n.Nodes.Add(c.Name, c.Name + "  " + c.Type.ToLowerInvariant(), c.Pk ? "key" : "col", c.Pk ? "key" : "col");
    }
    void Pick(TreeNode n)
    {
        if (busy) return;
        if (n.Tag is Table) { table = ((Table)n.Tag).Name; tree.SelectedNode = n; ShowTab("Browse"); }
        else if (n.Parent == null) { table = ""; tree.SelectedNode = n; ShowTab("Structure"); }
        else if (n.Parent.Tag is Table) Pick(n.Parent);
    }

    // ---------------------------------------------------------------- tabs
    void ShowTab(string name)
    {
        if (busy) return;
        crumbs.Db = file != null ? ai.Db.Db : ""; crumbs.Table = table; crumbs.Invalidate();
        var list = file == null ? new[] { "SQL", "Designer", "Guide" } : table == "" ? new[] { "Structure", "SQL", "Export", "Import", "Routines", "Triggers", "Designer", "Guide" } : new[] { "Browse", "Structure", "SQL", "Insert", "Export", "Triggers", "Guide" };
        if (!list.Contains(name)) name = list[0];
        tabs.Set(list, name);
        page.Clear(); aiNote = null;
        if (name == "Guide") { GuideTab(); return; }
        if (file == null && dbReady && name != "Designer") { Welcome(); return; }
        if (!dbReady) { page.Add(new Bar(1, "Starting the built-in database...")); return; }
        switch (name)
        {
            case "Browse": browseOffset = 0; Browse(); break;
            case "Structure": Structure(); break;
            case "SQL": SqlTab(); break;
            case "Insert": InsertTab(); break;
            case "Export": ExportTab(); break;
            case "Import": ImportTab(); break;
            case "Designer": DesignTab(); break;
            case "Routines": Show("SELECT routine_name AS Name, routine_type AS Type, IFNULL(dtd_identifier, '') AS `Returns`, REPLACE(REPLACE(LEFT(routine_definition, 120), '\\n', ' '), '\\r', ' ') AS Definition " +
                "FROM information_schema.routines WHERE routine_schema = DATABASE() ORDER BY routine_type, routine_name;", "There are no stored procedures or functions in this database."); break;
            case "Triggers": Show("SELECT trigger_name AS Name, event_object_table AS `Table`, action_timing AS `Time`, event_manipulation AS Event, REPLACE(REPLACE(LEFT(action_statement, 120), '\\n', ' '), '\\r', ' ') AS Statement " +
                "FROM information_schema.triggers WHERE trigger_schema = DATABASE()" + (table != "" ? " AND event_object_table = " + Q(table) : "") + " ORDER BY event_object_table, trigger_name;", "There are no triggers" + (table != "" ? " on " + table : "") + "."); break;
        }
    }
    static string Q(string s) { return "'" + s.Replace("\\", "\\\\").Replace("'", "''") + "'"; }
    static string B(string s) { return "`" + s.Replace("`", "``") + "`"; }
    void Message(int kind, string text) { var b = page.Add(new Bar(kind, text)); page.ScrollTo(b); }

    void Welcome()
    {
        var box = page.Add(new Box("Open a database"));
        var w = new Words("Open the .sql file of your lab database. TEXTtoSQL Admin loads it into its own built-in MariaDB, so your file is never changed. " +
            "No file yet? Paste a scenario and the AI designs the database for you. New here? Open the Guide tab (F1).", Pm.Sans, Pm.Text);
        w.Location = new Point(16, box.Top0); w.Size = new Size(700, 44); box.Controls.Add(w);
        var b = new PButton("Open .sql file..."); b.Location = new Point(16, box.Top0 + 52); b.Click += (s, e) => OpenDialog(); box.Controls.Add(b);
        var dz = new PButton("Design from scenario..."); dz.Location = new Point(b.Right + 8, box.Top0 + 52); dz.Click += (s, e) => ShowTab("Designer"); box.Controls.Add(dz);
        box.Inner = 84; page.Relayout();
    }

    // ---- Guide: how to use the app, one box per topic
    static readonly string[][] GuideText =
    {
        new[] { "Getting started",
            "1.  Press Open .sql file (or Open .sql... at the top left, or Ctrl+O) and pick the file of your lab database, for example lab6.sql.\n" +
            "2.  The tables appear on the left and the SQL tab opens. Type SQL and press Go, or ask in plain English.\n" +
            "3.  No file? Press Design from scenario and let the AI build the tables for you.\n" +
            "Your .sql file is never changed: the app loads it into its own built-in MariaDB and works on that copy. Everything runs on this PC, with no internet." },
        new[] { "The screen",
            "\u2022  Left: the database and its tables. Click a table to open it; click the small + to see its columns (keys have a key icon).\n" +
            "\u2022  Top bar: where you are, Server \u00bb Database \u00bb Table.\n" +
            "\u2022  Tabs: what you can do with the database, or with the table you clicked.\n" +
            "\u2022  Bottom left: whether the database and the AI are ready." },
        new[] { "SQL tab: run your own SQL",
            "\u2022  Type one or more statements, each ending with ; and press Go (or Ctrl+Enter).\n" +
            "\u2022  Every statement gets its own result: a green bar (rows shown, time taken), the query, and the result table. An error shows in red with the exact MySQL message, for example #1054 - Unknown column.\n" +
            "•  A blue \"Stopped by SIGNAL\" bar is a trigger or procedure refusing a statement on purpose, which is what a \"must fail\" test wants to see. The statements after it still run.\n" +
            "\u2022  Delimiter: for procedures, functions and triggers, set it to $$ and end each statement with $$ instead of ;.\n" +
            "\u2022  Show this query here again: keeps your SQL in the box after Go.\n" +
            "\u2022  Rollback when finished: runs your SQL, shows the result, then undoes changes to data. Good for trying an UPDATE or DELETE safely.\n" +
            "\u2022  Enable foreign key checks: untick only if you must insert rows in an order the keys would refuse.\n" +
            "\u2022  Clear empties the box, Format lays the SQL out on lines, Copy puts it on the clipboard. Under each result: Copy to clipboard and Export CSV." },
        new[] { "Ask in plain English",
            "Type a question at the top of the SQL tab, for example \"Show each department and how many employees work in it\", and press Write SQL (or Enter). You can paste a whole assignment question, several lines long; Shift+Enter starts a new line.\n" +
            "The AI writes the SQL into the box, tests it on a copy of the database, fixes its own errors, then runs it and shows the result. A yellow bar means \"check this answer\".\n" +
            "It is a small offline model: it can be wrong. Read the SQL, and check the result makes sense before you hand it in." },
        new[] { "Designer: a database from a scenario",
            "Paste a scenario (what must be stored and how things are linked) into the Designer tab and press Design. The AI designs the tables, primary and foreign keys, builds them and checks them.\n" +
            "The new tables become the open database; they are empty. Their SQL appears in the SQL tab, and the relationships (1 : many) are listed above it. Use Export to save the design as a .sql file." },
        new[] { "Browse, Structure and Insert",
            "\u2022  Browse: the rows of a table, 25 at a time. Use << < > >> to move and Number of rows to show more.\n" +
            "\u2022  Structure: for the database, its tables with row counts and sizes; for a table, its columns (type, NULL, default, key), indexes and foreign keys.\n" +
            "\u2022  Insert: a form for adding one row. Fill the values, tick Null to leave one empty, then press Go." },
        new[] { "Export and Import",
            "\u2022  Export: save the whole database, or one table, as SQL (CREATE TABLE and INSERT statements, plus triggers and routines) or as CSV for Excel.\n" +
            "\u2022  Import: run another .sql file on the open database (adds tables or rows), or open it instead of the current one." },
        new[] { "Routines and Triggers",
            "\u2022  Routines: the stored procedures (CREATE PROCEDURE, run with CALL) and functions (CREATE FUNCTION, used inside a query) in the database.\n" +
            "\u2022  Triggers: code that runs by itself BEFORE or AFTER an INSERT, UPDATE or DELETE on a table. The list shows the table, the time, the event and the code.\n" +
            "Create them in the SQL tab with the $$ delimiter, or ask the AI; the lists only show what exists." },
        new[] { "Undo and safety",
            "\u2022  Reset (top left) reloads your .sql file and undoes every change made in this session.\n" +
            "\u2022  Changes stay only in the built-in database and are lost when you close the app. To keep them, use Export.\n" +
            "\u2022  Each statement may run for up to 60 seconds, and a result shows at most 1,000 rows." },
        new[] { "Shortcuts and tips",
            "Ctrl+Enter  run the SQL (Go)      Enter  ask the AI (in the question box)      Ctrl+O  open a .sql file\n" +
            "F5  refresh the tab      F1  this guide\n" +
            "On a 4 GB PC, open either TextToSQL.exe or TextToSQL Admin.exe, not both: each one loads the AI model." },
    };
    void GuideTab()
    {
        foreach (var sec in GuideText) page.Add(new Doc(sec[0], sec[1]));
        page.Add(new Words(Brand.Name + " Admin by " + Brand.Author, Pm.Small, Pm.Mute));
        page.Relayout();
    }

    // ---- Designer: a scenario in plain English becomes tested tables (the same designer as TextToSQL.exe)
    readonly TextBox scenario = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, WordWrap = true, BorderStyle = BorderStyle.FixedSingle };
    PButton designB;
    void DesignTab()
    {
        var box = page.Add(new Box("Design a database from a scenario"));
        var w = new Words("Paste the scenario: what must be stored and how the things are linked. The AI designs the tables, keys and relationships, " +
            "builds them in the built-in database and checks them. " + (aiReady ? "" : "The AI is " + aiState), Pm.Sans, Pm.Text);
        w.Location = new Point(16, box.Top0); w.Height = 44; box.Controls.Add(w);
        scenario.Location = new Point(16, box.Top0 + 50); scenario.Height = 220; scenario.Font = Pm.Sans; box.Controls.Add(scenario);
        designB = new PButton("Design"); designB.Width = 90; designB.Enabled = aiReady && !busy; designB.Click += (s, e) => Design(); designB.BackColor = Color.Transparent; box.Controls.Add(designB);
        var tip = new Label { Text = file != null ? "The design replaces " + Path.GetFileName(file) + " as the open database (your file is not changed)." : "The new tables start empty. Save them with Export.", AutoSize = true, ForeColor = Pm.Mute, Font = Pm.Small, BackColor = Color.Transparent };
        box.Controls.Add(tip);
        box.FootHeight = 52; box.Inner = 50 + 220 + 10;
        box.Resize += (s, e) =>
        {
            w.Width = box.Width - 32; scenario.Width = box.Width - 32;
            int fy = box.Height - box.FootHeight; tip.Location = new Point(16, fy + 18); designB.Location = new Point(box.Width - designB.Width - 16, fy + 11);
        };
        page.Keep(scenario); page.Relayout(); scenario.Focus();
    }
    void Design()
    {
        if (busy || !aiReady) return;
        string text = scenario.Text.Replace("\r", "").Trim();
        if (text.Length < 40) { Message(1, "Paste the scenario first: describe what must be stored and how the things are linked."); scenario.Focus(); return; }
        var bar = page.Add(new Bar(1, "Designing the tables...")); page.ScrollTo(bar);
        string before = file; Answer a = null;
        Bg(() =>
        {
            lock (ai)
            {
                string keepOld = null;
                if (before != null) { keepOld = Path.Combine(Paths.Work, "before.sql"); File.Copy(before, keepOld, true); }
                try { a = ai.Design(text, st => Later(() => { if (!bar.IsDisposed) { bar.Text = st; bar.Invalidate(); } }), null); }
                finally
                {   // no usable design: bring the previous database back
                    if (a == null || a.Output == "")
                    {
                        if (keepOld != null) { if (before == Assistant.DesignFile) File.Copy(keepOld, before, true); ai.Open(before); }
                        else { ai.Db.Tables.Clear(); ai.Db.Db = ""; }
                    }
                }
                if (a.Output != "") ai.Warm();
            }
        }, () =>
        {
            if (a.Output == "")
            {
                if (!bar.IsDisposed) page.Remove(bar);
                Message(2, "The AI could not design tables that build" + (a.Error != "" ? ": " + a.Error : ".") + " Add more detail to the scenario and try again.");
                return;
            }
            file = Assistant.DesignFile; table = ""; BuildTree(); Status();
            ShowTab("SQL"); sql.Text = a.Sql; sql.T.SelectionStart = 0; sql.T.ScrollToCaret();
            int n = ai.Db.Tables.Count;
            Note(a.Ok && a.Notes.Count == 0 ? 0 : 1, "Designed and built " + n + (n == 1 ? " table" : " tables") + " in " + a.Seconds.ToString("0", CultureInfo.InvariantCulture) + " s. The tables are empty; their SQL is in the box below. Save it with Export." +
                (a.Notes.Count > 0 ? "\nCheck: " + string.Join("; ", a.Notes.Select(x => x.Split('\n')[0])) + "." : "") +
                (a.Error != "" ? "\nMariaDB said: " + a.Error : "") + "\nRelationships:\n" + a.Output.Trim());
        });
    }

    // ---- SQL tab
    Words aiHint;
    string AiHint() { return aiReady ? "Enter asks, Shift+Enter starts a new line. The AI writes the SQL into the box below, tests it on a copy of the database, then runs it. Reset undoes any change." : "The AI is " + aiState + " You can type SQL below meanwhile."; }
    void SqlTab()
    {
        var askBox = page.Add(new Box("Ask in plain English"));
        ask.Location = new Point(16, askBox.Top0 + 2); askBox.Controls.Add(ask);
        write = new PButton("Write SQL"); write.Enabled = aiReady && !busy; write.Click += (s, e) => Write(); askBox.Controls.Add(write);
        var hint = aiHint = new Words(AiHint(), Pm.Small, Pm.Mute);
        hint.Location = new Point(16, askBox.Top0 + ask.Height + 10); askBox.Controls.Add(hint);
        askBox.Inner = ask.Height + 32;
        askBox.Resize += (s, e) => { write.Location = new Point(askBox.Width - write.Width - 16, askBox.Top0); ask.Width = write.Left - 26; hint.Width = askBox.Width - 32; hint.Height = 20; };

        var box = page.Add(new Box("Run SQL query/queries on database " + ai.Db.Db + ":"));
        sql.Location = new Point(16, box.Top0); box.Controls.Add(sql);
        var clear = new PButton("Clear"); clear.Click += (s, e) => { sql.Text = ""; sql.T.Focus(); };
        var format = new PButton("Format"); format.Click += (s, e) => { sql.Text = Hl.Format(sql.Text); };
        var copy = new PButton("Copy"); copy.Click += (s, e) => { if (sql.Text.Trim() == "") return; try { Clipboard.SetText(sql.Text.Replace("\r", "").Replace("\n", "\r\n")); copy.Text = "Copied"; } catch { } };
        sql.T.TextChanged += (s, e) => { if (!copy.IsDisposed && copy.Text != "Copy") copy.Text = "Copy"; };
        foreach (var c in new Control[] { clear, format, copy }) box.Controls.Add(c);
        var dl = new Label { Text = "Delimiter", AutoSize = true, BackColor = Color.Transparent };
        go = new PButton("Go"); go.Width = 64; go.Enabled = !busy; go.Click += (s, e) => Go();
        foreach (var c in new Control[] { dl, delim, again, rollback, fkeys, go }) { box.Controls.Add(c); if (!(c is TextBox)) c.BackColor = Color.Transparent; }
        box.FootHeight = 52; box.Inner = sql.Height + 46;
        box.Resize += (s, e) =>
        {
            sql.Width = box.Width - 32; int y = sql.Bottom + 10;
            clear.Location = new Point(16, y); format.Location = new Point(clear.Right + 2, y); copy.Location = new Point(format.Right + 2, y);
            int fy = box.Height - box.FootHeight;
            dl.Location = new Point(16, fy + 17); delim.Location = new Point(dl.Right + 6, fy + 13);
            again.Location = new Point(delim.Right + 22, fy + 16); rollback.Location = new Point(again.Right + 18, fy + 16); fkeys.Location = new Point(rollback.Right + 18, fy + 16);
            go.Location = new Point(box.Width - go.Width - 16, fy + 11);
        };
        page.Keep(sql); page.Keep(ask); page.Keep(delim); page.Keep(again); page.Keep(rollback); page.Keep(fkeys);
        page.Relayout();
        sql.T.Focus();
    }

    void Write()
    {
        if (busy || !aiReady || file == null) return;
        string q = ask.Text.Replace("\r", "").Trim(); if (q == "") { ask.Focus(); return; }
        if (tabs.Active != "SQL") ShowTab("SQL");
        RemoveResults();
        string before = sql.Text; bool first = true; Answer a = null;
        sql.Text = "";
        Bg(() =>
        {
            a = ai.Ask(q, s => Later(() => { aiState = s; Status(); }),
                s => Later(() => { if (first) { first = false; } sql.Append(s); }));
        }, () =>
        {
            aiState = "ready"; Status();
            if (a.IsText) { sql.Text = before; Note(1, a.Text); return; }
            sql.Text = a.Sql;
            if (!a.Ok) Note(2, "The AI could not write SQL that runs" + (a.Error != "" ? ": " + a.Error : ".") + " Fix it by hand, or ask again in other words.");
            else
            {
                // a note can run over several lines (the other draft's SQL): show all of it
                if (a.Notes.Count > 0) Note(1, "Written, tested and run. Check this answer:\n" + string.Join("\n", a.Notes.Select(n => n.Trim())));
                else Note(0, "Written, tested and run in " + a.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s.");
                Go(true);   // no need to press Go: the result appears below at once
            }
        });
    }
    // the AI's message sits between the ask box and the SQL box
    void Note(int kind, string text)
    {
        if (aiNote != null) page.Remove(aiNote);
        aiNote = page.Insert(1, new Bar(kind, text));
    }
    Control resultsStart;
    void RemoveResults()
    {
        if (resultsStart != null && !resultsStart.IsDisposed) { var p = resultsStart; page.RemoveAfter(p); page.Remove(p); }
        resultsStart = null;
    }

    void Go() { Go(false); }
    // fromAi: the AI's note above the SQL box stays
    void Go(bool fromAi)
    {
        if (busy || file == null) return;
        string text = sql.Text; if (text.Trim() == "") { sql.T.Focus(); return; }
        if (aiNote != null && !fromAi) { page.Remove(aiNote); aiNote = null; }
        RemoveResults();
        string d = delim.Text.Trim(); if (d == "") d = ";";
        string body = (d != ";" ? "DELIMITER " + d + "\n" : "") + text + (d != ";" ? "\nDELIMITER ;" : "");
        bool rb = rollback.Checked, fk = fkeys.Checked;
        Run(body, rb, fk, false, null);
        if (!again.Checked) sql.Text = "";
    }

    // runs statements, shows each result, keeps the changes
    void Run(string body, bool rb, bool fk, bool summary, string label)
    {
        var pre = new List<string> { "SET SESSION max_statement_time=60", "SET SESSION sql_select_limit=1000" };
        if (!fk) pre.Add("SET FOREIGN_KEY_CHECKS=0");
        if (rb) pre.Add("START TRANSACTION");
        string full = string.Join(";\n", pre) + ";\n" + body + (rb ? "\n;\nROLLBACK;" : "");
        bool change = !Sandbox.IsReadOnly(body);
        List<Stmt> res = null; var sw = Stopwatch.StartNew();
        Bg(() =>
        {
            // a trigger or procedure with SIGNAL is tested with statements that must fail: run past them, as the engine does
            bool signal = change && Regex.IsMatch(body, @"\bSIGNAL\s+SQLSTATE\b", RegexOptions.IgnoreCase);
            var r = ai.Db.Exec(full, "-t -vvv" + (signal ? " --force" : ""), 120);
            res = Stmt.Parse(r.Output, r.Ok && !signal ? "" : r.Error);   // with --force the client reports success, so read its errors anyway
            res.RemoveAll(s => s.Error == "" && (pre.Contains(s.Sql) || (rb && s.Sql == "ROLLBACK") || s.Sql == ""));
            if (change && !rb) { ai.Keep(body); ai.Db.ReadSchema(); }
        }, () =>
        {
            if (change && !rb) BuildTree();
            Control first = null;
            if (summary)
            {
                var bad = res.FirstOrDefault(s => s.Error != "");
                first = page.Add(bad == null ? new Bar(0, "Import has been successfully finished, " + res.Count + " queries executed. (" + label + ")") : new Bar(2, "Import stopped at an error: " + bad.Error));
                if (bad != null && bad.Sql != "") page.Add(new Echo(bad.Sql));
            }
            else
            {
                if (res.Count == 0) first = page.Add(new Bar(0, "MySQL returned an empty result set (i.e. zero rows). (Query took " + (sw.Elapsed.TotalSeconds).ToString("0.0000", CultureInfo.InvariantCulture) + " seconds.)"));
                foreach (var s in res) { var c = Show(s); if (first == null) first = c; }
                if (rb && change) page.Add(new Bar(1, "Rolled back: changes to data were undone (CREATE, ALTER and DROP cannot be rolled back)."));
            }
            resultsStart = first;
            // scroll once the page has grown to hold the results, or the scroll is cut short
            if (first != null) { page.Relayout(); var f = first; Later(() => { if (!f.IsDisposed && f.Bottom > page.ClientSize.Height - 24) page.ScrollTo(f); }); }
        });
    }

    // one statement's result, the way a web admin page shows it
    Control Show(Stmt s)
    {
        string took = s.Time != "" ? " (Query took " + decimal.Parse(s.Time, CultureInfo.InvariantCulture).ToString("0.0000", CultureInfo.InvariantCulture) + " seconds.)" : "";
        Control first;
        if (s.Error.StartsWith("#1644 "))
        {   // raised by a SIGNAL in a trigger or procedure: the refusal a "must fail" test is looking for
            first = page.Add(new Bar(1, "Stopped by SIGNAL, as a test that must fail expects\nMySQL said:  " + s.Error));
            if (s.Sql != "") page.Add(new Echo(s.Sql));
            return first;
        }
        if (s.Error != "")
        {
            first = page.Add(new Bar(2, "Error\nMySQL said:  " + s.Error));
            if (s.Sql != "") page.Add(new Echo(s.Sql));
            return first;
        }
        if (s.Tables.Count > 0)
        {
            first = null;
            foreach (var t in s.Tables)
            {
                int n = t.Rows.Count;
                string tk = s.Time != "" ? ", Query took " + Took(s) + " seconds." : "";
                var bar = page.Add(new Bar(0, n == 0 ? "MySQL returned an empty result set (i.e. zero rows)." + took : "Showing rows 0 - " + (n - 1) + " (" + n + " total" + (n >= 1000 ? ", limited to 1000" : "") + tk + ")"));
                if (first == null) { first = bar; page.Add(new Echo(s.Sql)); }
                if (n > 0) Rows(t);
            }
            if (s.Info != "") page.Add(new Bar(0, s.Info + took));
            return first;
        }
        first = page.Add(new Bar(0, s.Empty ? "MySQL returned an empty result set (i.e. zero rows)." + took : (s.Info != "" ? Pretty(s.Info) : "Done.") + took));
        page.Add(new Echo(s.Sql));
        return first;
    }
    static string Pretty(string info)
    {
        var m = Regex.Match(info, @"^(\d+) rows? affected");
        return m.Success ? (m.Groups[1].Value == "1" ? "1 row affected." : m.Groups[1].Value + " rows affected.") + info.Substring(m.Length).Replace("\n", "  ") : info;
    }
    void Rows(Block t)
    {
        var g = page.Add(new RGrid(t, false), false);
        var ops = new Row();
        var copy = ops.Put(new PButton("Copy to clipboard")); copy.Click += (s, e) => { try { Clipboard.SetText(g.Tsv()); copy.Text = "Copied"; } catch { } };
        var csv = ops.Put(new PButton("Export CSV..."));
        csv.Click += (s, e) =>
        {
            using (var d = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = (table != "" ? table : "result") + ".csv" })
                if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllText(d.FileName, g.Csv(), new UTF8Encoding(true));
        };
        page.Add(ops);
    }

    // ---- Browse
    void Browse()
    {
        string tb = table; int off = browseOffset, size = browseSize; List<Stmt> res = null; long total = 0;
        Bg(() =>
        {
            var c = ai.Db.Rows("SELECT COUNT(*) FROM " + B(tb) + ";"); if (c.Count > 0) long.TryParse(c[0][0], out total);
            var r = ai.Db.Exec("SELECT * FROM " + B(tb) + " LIMIT " + off + ", " + size + ";", "-t -vvv", 60);
            res = Stmt.Parse(r.Output, r.Ok ? "" : r.Error);
        }, () =>
        {
            var nav = new Row();
            var firstB = nav.Put(new PButton("<<")); var prevB = nav.Put(new PButton("<"), 2);
            var nextB = nav.Put(new PButton(">"), 8); var lastB = nav.Put(new PButton(">>"), 2);
            var lbl = nav.Put(new Label { Text = "Number of rows:", AutoSize = true, Top = 7, Font = Pm.Sans }, 24);
            var pick = nav.Put(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70, Top = 3, Font = Pm.Sans }, 6);
            foreach (var n in new[] { 25, 50, 100, 250, 500 }) pick.Items.Add(n);
            // a selection made before the window exists can be lost, so it is set again once it does
            pick.SelectedItem = size; pick.HandleCreated += (s, e) => { if (!size.Equals(pick.SelectedItem)) pick.SelectedItem = size; };
            pick.SelectedIndexChanged += (s, e) => { if (pick.SelectedItem == null || (int)pick.SelectedItem == browseSize) return; browseSize = (int)pick.SelectedItem; browseOffset = 0; ShowTab("Browse"); };
            firstB.Enabled = prevB.Enabled = off > 0; nextB.Enabled = lastB.Enabled = off + size < total;
            firstB.Click += (s, e) => { browseOffset = 0; ShowTab("Browse"); };
            prevB.Click += (s, e) => { browseOffset = Math.Max(0, off - size); Reload(); };
            nextB.Click += (s, e) => { browseOffset = off + size; Reload(); };
            lastB.Click += (s, e) => { browseOffset = (int)Math.Max(0, (total - 1) / size * size); Reload(); };
            var st = res.FirstOrDefault();
            if (st == null || st.Error != "") { page.Add(new Bar(2, st == null ? "No result." : "MySQL said:  " + st.Error)); return; }
            if (total == 0) { page.Add(new Bar(0, "MySQL returned an empty result set (i.e. zero rows). (Query took " + Took(st) + " seconds.)")); page.Add(new Echo("SELECT * FROM " + B(tb))); return; }
            int shown = st.Tables.Count > 0 ? st.Tables[0].Rows.Count : 0;
            page.Add(new Bar(0, "Showing rows " + off + " - " + (off + shown - 1) + " (" + total + " total, Query took " + Took(st) + " seconds.)"));
            page.Add(new Echo("SELECT * FROM " + B(tb) + (off > 0 || total > size ? " LIMIT " + off + ", " + size : "")));
            page.Add(nav);
            if (st.Tables.Count > 0) Rows(st.Tables[0]);
        });
    }
    void Reload() { page.Clear(); Browse(); }
    static string Took(Stmt s) { decimal d; return decimal.TryParse(s.Time, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d.ToString("0.0000", CultureInfo.InvariantCulture) : "0.0000"; }

    // ---- read-only listings (structure, routines, triggers)
    void Show(string query, string none, string legend = null)
    {
        List<Stmt> res = null;
        Bg(() => { var r = ai.Db.Exec(query, "-t -vvv", 60); res = Stmt.Parse(r.Output, r.Ok ? "" : r.Error); }, () =>
        {
            foreach (var s in res)
            {
                if (s.Error != "") { page.Add(new Bar(2, "MySQL said:  " + s.Error)); continue; }
                if (s.Tables.Count == 0 || s.Tables[0].Rows.Count == 0) { if (none != null) page.Add(new Bar(1, none)); continue; }
                if (legend != null) page.Add(new Words(legend, Pm.Bold, Pm.Text));
                page.Add(new RGrid(s.Tables[0], false), false);
            }
        });
    }
    void Structure()
    {
        if (table == "")
        {
            Show("SELECT table_name AS `Table`, IF(table_type = 'VIEW', 'View', 'Table') AS `Kind`, IFNULL(table_rows, 0) AS `Rows`, IFNULL(engine, '-') AS `Type`, IFNULL(table_collation, '-') AS Collation, " +
                "ROUND((IFNULL(data_length, 0) + IFNULL(index_length, 0)) / 1024, 1) AS `Size (KiB)` FROM information_schema.tables WHERE table_schema = DATABASE() ORDER BY table_name;", "This database has no tables yet.");
            return;
        }
        Show("SELECT ordinal_position AS `#`, column_name AS Name, column_type AS Type, IFNULL(collation_name, '') AS Collation, is_nullable AS `Null`, IFNULL(column_default, 'None') AS `Default`, " +
            "column_key AS `Key`, extra AS Extra FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = " + Q(table) + " ORDER BY ordinal_position;\n" +
            "SELECT index_name AS Keyname, IF(non_unique = 0, 'Yes', 'No') AS `Unique`, GROUP_CONCAT(column_name ORDER BY seq_in_index) AS `Column(s)`, index_type AS Type " +
            "FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = " + Q(table) + " GROUP BY index_name, non_unique, index_type;\n" +
            "SELECT column_name AS `Column`, CONCAT(referenced_table_name, '.', referenced_column_name) AS `References`, constraint_name AS Constraint_Name " +
            "FROM information_schema.key_column_usage WHERE table_schema = DATABASE() AND table_name = " + Q(table) + " AND referenced_table_name IS NOT NULL;", null);
    }

    // ---- Insert
    void InsertTab()
    {
        string tb = table; List<string[]> cols = null;
        Bg(() => cols = ai.Db.Rows("SELECT column_name, column_type, is_nullable, IFNULL(column_default, ''), extra FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = " + Q(tb) + " ORDER BY ordinal_position;"), () =>
        {
            var box = page.Add(new Box("Insert a row into " + tb));
            int y = box.Top0;
            var head = new[] { "Column", "Type", "Null", "Value" }; var xs = new[] { 16, 220, 420, 480 };
            for (int i = 0; i < 4; i++) box.Controls.Add(new Label { Text = head[i], Font = Pm.Bold, ForeColor = Pm.Link, AutoSize = true, Location = new Point(xs[i], y), BackColor = Color.Transparent });
            y += 28;
            var fields = new List<Tuple<string[], CheckBox, TextBox>>();
            foreach (var c in cols)
            {
                box.Controls.Add(new Label { Text = c[0], Font = Pm.Bold, AutoSize = true, Location = new Point(xs[0], y + 4), BackColor = Color.Transparent, UseMnemonic = false });
                box.Controls.Add(new Label { Text = c[1], ForeColor = Pm.Mute, AutoSize = true, Location = new Point(xs[1], y + 4), BackColor = Color.Transparent, UseMnemonic = false });
                CheckBox nul = null;
                if (c[2] == "YES") { nul = new CheckBox { Location = new Point(xs[2] + 6, y + 4), AutoSize = true, BackColor = Color.Transparent }; box.Controls.Add(nul); }
                var tbx = new TextBox { Location = new Point(xs[3], y), Width = 360, Font = Pm.Sans };
                if (c[4].Contains("auto_increment")) tbx.Text = "";
                box.Controls.Add(tbx);
                if (c[4].Contains("auto_increment")) box.Controls.Add(new Label { Text = "leave empty for the next number", ForeColor = Pm.Mute, Font = Pm.Small, AutoSize = true, Location = new Point(xs[3] + 368, y + 5), BackColor = Color.Transparent });
                if (nul != null) { var t = tbx; nul.CheckedChanged += (s, e) => t.Enabled = !((CheckBox)s).Checked; }
                fields.Add(Tuple.Create(c, nul, tbx));
                y += 32;
            }
            var ins = new PButton("Go"); ins.Width = 64; box.Controls.Add(ins);
            box.FootHeight = 52; box.Inner = y - box.Top0;
            box.Resize += (s, e) => ins.Location = new Point(box.Width - ins.Width - 16, box.Height - box.FootHeight + 11);
            ins.Click += (s, e) =>
            {
                var names = new List<string>(); var vals = new List<string>();
                foreach (var f in fields)
                {
                    string v = f.Item3.Text;
                    if (f.Item2 != null && f.Item2.Checked) { names.Add(B(f.Item1[0])); vals.Add("NULL"); continue; }
                    if (v == "" && (f.Item1[4].Contains("auto_increment") || f.Item1[3] != "")) continue;
                    decimal d;
                    bool num = Regex.IsMatch(f.Item1[1], @"^(tinyint|smallint|mediumint|int|bigint|decimal|float|double|numeric)", RegexOptions.IgnoreCase);
                    names.Add(B(f.Item1[0])); vals.Add(num && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? v : Q(v));
                }
                RemoveResults();
                Run("INSERT INTO " + B(tb) + " (" + string.Join(", ", names) + ") VALUES (" + string.Join(", ", vals) + ");", false, true, false, null);
            };
            page.Relayout();
        });
    }

    // ---- Export
    void ExportTab()
    {
        var box = page.Add(new Box(table == "" ? "Export the database " + ai.Db.Db : "Export the table " + table));
        int y = box.Top0;
        var asSql = new RadioButton { Text = "SQL (CREATE TABLE and INSERT statements, plus " + (table == "" ? "views, triggers and routines)" : "its triggers)"), Checked = true, AutoSize = true, Location = new Point(16, y), BackColor = Color.Transparent };
        var asCsv = new RadioButton { Text = "CSV (rows only, opens in Excel)", AutoSize = true, Location = new Point(16, y + 28), BackColor = Color.Transparent, Enabled = table != "" };
        var structure = new CheckBox { Text = "Structure", Checked = true, AutoSize = true, Location = new Point(36, y + 60), BackColor = Color.Transparent };
        var data = new CheckBox { Text = "Data", Checked = true, AutoSize = true, Location = new Point(150, y + 60), BackColor = Color.Transparent };
        asCsv.CheckedChanged += (s, e) => structure.Enabled = data.Enabled = !asCsv.Checked;
        foreach (var c in new Control[] { asSql, asCsv, structure, data }) box.Controls.Add(c);
        var ex = new PButton("Export..."); box.Controls.Add(ex);
        box.FootHeight = 52; box.Inner = 88;
        box.Resize += (s, e) => ex.Location = new Point(box.Width - ex.Width - 16, box.Height - box.FootHeight + 11);
        ex.Click += (s, e) =>
        {
            bool csv = asCsv.Checked, st = structure.Checked, dt = data.Checked; string tb = table;
            using (var d = new SaveFileDialog { Filter = csv ? "CSV (*.csv)|*.csv" : "SQL (*.sql)|*.sql", FileName = (tb != "" ? tb : ai.Db.Db) + (csv ? ".csv" : ".sql") })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string path = d.FileName;
                Bg(() => File.WriteAllText(path, csv ? Csv(tb) : Dump(tb, st, dt), new UTF8Encoding(csv)), () => Message(0, "Saved " + path));
            }
        };
        page.Relayout();
    }
    string Raw(string query) { var r = ai.Db.Exec(query, "-N -B -r", 60); if (!r.Ok) throw new Exception(r.Error); return r.Output; }
    static string NoDefiner(string s) { return Regex.Replace(s, @"\s+DEFINER\s*=\s*`[^`]*`@`[^`]*`", "", RegexOptions.IgnoreCase); }
    string Dump(string only, bool structure, bool data)
    {
        var sb = new StringBuilder();
        sb.Append("-- " + Brand.Name + " Admin SQL dump\n-- Database: " + ai.Db.Db + "\n-- Exported: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "\n\n");
        sb.Append("SET FOREIGN_KEY_CHECKS=0;\n\n");
        var tables = ai.Db.Tables.Where(t => only == "" || t.Name.Equals(only, StringComparison.OrdinalIgnoreCase)).OrderBy(t => t.IsView).ToList();
        foreach (var t in tables)
        {
            if (structure)
            {
                var o = Raw((t.IsView ? "SHOW CREATE VIEW " : "SHOW CREATE TABLE ") + B(t.Name) + ";").TrimEnd('\n');
                var parts = o.Split('\t');
                if (parts.Length > 1) sb.Append("DROP " + (t.IsView ? "VIEW" : "TABLE") + " IF EXISTS " + B(t.Name) + ";\n" + NoDefiner(parts[1]) + ";\n\n");
            }
            if (data && !t.IsView && t.Cols.Count > 0)
            {
                string sel = "SELECT CONCAT('(', CONCAT_WS(',', " + string.Join(", ", t.Cols.Select(c => @"REPLACE(REPLACE(QUOTE(" + B(c.Name) + @"), '\r', '\\r'), '\n', '\\n')")) + "), ')') FROM " + B(t.Name) + ";";
                var rows = Raw(sel).Split('\n').Where(l => l.Length > 0).ToList();
                for (int i = 0; i < rows.Count; i += 100)
                    sb.Append("INSERT INTO " + B(t.Name) + " (" + string.Join(", ", t.Cols.Select(c => B(c.Name))) + ") VALUES\n" + string.Join(",\n", rows.Skip(i).Take(100)) + ";\n");
                if (rows.Count > 0) sb.Append("\n");
            }
        }
        if (structure)
        {
            foreach (var tr in ai.Db.Rows("SELECT trigger_name FROM information_schema.triggers WHERE trigger_schema = DATABASE()" + (only != "" ? " AND event_object_table = " + Q(only) : "") + ";"))
            {
                var parts = Raw("SHOW CREATE TRIGGER " + B(tr[0]) + ";").Split('\t');
                if (parts.Length > 2) sb.Append("DELIMITER $$\n" + NoDefiner(parts[2]).Trim() + " $$\nDELIMITER ;\n\n");
            }
            if (only == "")
                foreach (var rt in ai.Db.Rows("SELECT routine_name, routine_type FROM information_schema.routines WHERE routine_schema = DATABASE();"))
                {
                    var parts = Raw("SHOW CREATE " + rt[1] + " " + B(rt[0]) + ";").Split('\t');
                    if (parts.Length > 2) sb.Append("DELIMITER $$\n" + NoDefiner(parts[2]).Trim() + " $$\nDELIMITER ;\n\n");
                }
        }
        sb.Append("SET FOREIGN_KEY_CHECKS=1;\n");
        return sb.ToString();
    }
    string Csv(string tb)
    {
        var r = ai.Db.Exec("SELECT * FROM " + B(tb) + ";", "-B", 60); if (!r.Ok) throw new Exception(r.Error);
        Func<string, string> un = v => Regex.Replace(v, @"\\(.)", m => m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value == "t" ? "\t" : m.Groups[1].Value == "0" ? "\0" : m.Groups[1].Value);
        Func<string, string> q = v => Regex.IsMatch(v, "[\",\r\n]") ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        var sb = new StringBuilder();
        foreach (var line in r.Output.Split('\n').Where(l => l.Length > 0)) sb.Append(string.Join(",", line.TrimEnd('\r').Split('\t').Select(v => q(un(v))))).Append("\r\n");
        return sb.ToString();
    }

    // ---- Import
    void ImportTab()
    {
        var box = page.Add(new Box("File to import"));
        int y = box.Top0;
        string chosen = null;
        var pickB = new PButton("Choose file..."); pickB.Location = new Point(16, y); box.Controls.Add(pickB);
        var name = new Label { Text = "No file chosen", AutoSize = true, Location = new Point(pickB.Right + 12, y + 6), ForeColor = Pm.Mute, BackColor = Color.Transparent, UseMnemonic = false }; box.Controls.Add(name);
        var add = new RadioButton { Text = "Run it on " + ai.Db.Db + " (adds tables or rows to what is there)", Checked = true, AutoSize = true, Location = new Point(16, y + 44), BackColor = Color.Transparent };
        var replace = new RadioButton { Text = "Open it instead of the current database (starts fresh)", AutoSize = true, Location = new Point(16, y + 72), BackColor = Color.Transparent };
        box.Controls.Add(add); box.Controls.Add(replace);
        var imp = new PButton("Import"); imp.Enabled = false; box.Controls.Add(imp);
        box.FootHeight = 52; box.Inner = 100;
        box.Resize += (s, e) => imp.Location = new Point(box.Width - imp.Width - 16, box.Height - box.FootHeight + 11);
        pickB.Click += (s, e) =>
        {
            using (var d = new OpenFileDialog { Filter = "SQL files (*.sql)|*.sql|All files|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) { chosen = d.FileName; name.Text = Path.GetFileName(chosen); name.ForeColor = Pm.Text; imp.Enabled = true; }
        };
        imp.Click += (s, e) =>
        {
            if (chosen == null) return;
            string f = chosen;
            if (replace.Checked) { Bg(() => { lock (ai) ai.Open(f); }, () => { file = f; try { File.WriteAllText(Settings, "last=" + f + "\n"); } catch { } AfterOpen(); }); return; }
            string text; using (var sr = new StreamReader(f, new UTF8Encoding(false), true)) text = sr.ReadToEnd();
            RemoveResults();
            Run(text, false, true, true, Path.GetFileName(f));
        };
        page.Relayout();
    }
}

static class AdminProgram
{
    [STAThread]
    static int Main(string[] args)
    {
        // leftovers of a previous crash (same folder name as TextToSQL.exe uses)
        try
        {
            foreach (var d in Directory.GetDirectories(Path.GetTempPath(), "TextToSQL_*"))
            {
                int id; if (!int.TryParse(Path.GetFileName(d).Substring(10), out id) || id == Process.GetCurrentProcess().Id) continue;
                bool alive = true; try { Process.GetProcessById(id); } catch (ArgumentException) { alive = false; }
                if (!alive) Directory.Delete(d, true);
            }
        }
        catch { }
        Directory.CreateDirectory(Paths.Work);
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new AdminForm(args.Length > 0 && File.Exists(args[0]) ? args[0] : null));
        return 0;
    }
}
