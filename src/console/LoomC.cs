// Ultra-lightweight native WinForms Console v7 — Unified Antigravity Outer Shell
// Flat Minimalism + 60 FPS Zero-Idle AnimClock + 3-Level Hierarchy with Local Date/Time.
// Target: .NET Framework 4.x csc.exe (C# 5.0 compatible), pure GDI+ (0 MB VRAM).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LoomC
{
    public class ChatMessage
    {
        public string Role;
        public string Content;
        public string Reasoning;
        public string TimeStr;
        public string Meta;
        public string StatusBadge;
        public bool ThinkingExpanded;
        public int PromptTokens;
        public int CompletionTokens;
        public int CachedTokens;
        public string ModelName;
        public double DecodeTps;
        public double TotalSec;
    }

    public class SessionRecord
    {
        public string Id;
        public string Title;
        public string UpdatedAt;
        public List<ChatMessage> Messages;
        public SessionRecord() { Messages = new List<ChatMessage>(); }
    }

    class MessageView : Panel
    {
        public ChatMessage Msg;
        private Panel _card;
        private BrandAvatarBox _avatarBox;
        private CleanLabel _hdrName;
        private CapsuleBadge _hdrBadge;
        private PillButton _thinkToggle;
        private RoundPanel _thinkCard;
        private RichTextBox _thinkBox;
        private RichTextBox _bodyBox;
        private Panel _footerRow;
        private IconButton _btnCopy;
        private UsagePill _usagePill;
        private CleanLabel _lblTimeMeta;
        private System.Windows.Forms.Timer _copyResetTimer;
        private Action _onRelayout;
        private bool _showUsage;
        private bool _streaming;

        public MessageView(ChatMessage msg, bool showUsage, Action onRelayout)
        {
            Msg = msg;
            _showUsage = showUsage;
            _onRelayout = onRelayout;

            BackColor = Palette.CanvasBg;
            Margin = new Padding(0, 6, 0, 8);
            Padding = new Padding(0);

            if (msg.Role == "user")
            {
                RoundPanel rp = new RoundPanel();
                rp.Radius = 16;
                rp.FillColor = Palette.UserBubbleBg;
                rp.BorderColor = Color.Transparent;
                rp.BorderWidth = 0f;
                _card = rp;
                Controls.Add(_card);

                _bodyBox = MakeRichBox(Palette.UserBubbleBg, Palette.Ink);
                _card.Controls.Add(_bodyBox);
                RenderPlain(_bodyBox, msg.Content);
            }
            else
            {
                _card = new Panel();
                _card.BackColor = Palette.CanvasBg;
                Controls.Add(_card);

                _avatarBox = new BrandAvatarBox();
                _avatarBox.Size = new Size(22, 22);
                _avatarBox.Location = new Point(0, 1);
                _card.Controls.Add(_avatarBox);

                _hdrName = new CleanLabel();
                _hdrName.Font = UiFonts.SmallBold;
                _hdrName.ForeColor = Palette.Ink;
                _hdrName.Text = !string.IsNullOrEmpty(msg.ModelName) ? msg.ModelName : "LoomC";
                _hdrName.Location = new Point(28, 1);
                int nameW = Math.Min(220, Math.Max(48, UiText.MeasureSize(_hdrName.Text, UiFonts.SmallBold).Width + 4));
                _hdrName.Size = new Size(nameW, 22);
                _card.Controls.Add(_hdrName);

                _hdrBadge = new CapsuleBadge();
                _hdrBadge.Font = UiFonts.Tiny;
                _hdrBadge.FillColor = Palette.Surface;
                _hdrBadge.TextColor = Palette.InkBody;
                _hdrBadge.Size = new Size(56, 18);
                _hdrBadge.Visible = false;
                _card.Controls.Add(_hdrBadge);

                _thinkToggle = new PillButton();
                _thinkToggle.Radius = 8;
                _thinkToggle.Font = UiFonts.Tiny;
                _thinkToggle.FillColor = Palette.FlatSurface;
                _thinkToggle.HoverColor = Palette.Surface;
                _thinkToggle.PressColor = Palette.SurfaceHover;
                _thinkToggle.BorderColor = Color.Transparent;
                _thinkToggle.TextColor = Palette.Muted;
                _thinkToggle.LeftIcon = UiIcon.ChevronRight;
                _thinkToggle.IconSize = 11;
                _thinkToggle.HAlign = StringAlignment.Near;
                _thinkToggle.Height = 26;
                _thinkToggle.Visible = false;
                _thinkToggle.Click += delegate
                {
                    Msg.ThinkingExpanded = !Msg.ThinkingExpanded;
                    UpdateContent(_streaming);
                    if (_onRelayout != null) _onRelayout();
                };
                _card.Controls.Add(_thinkToggle);

                _thinkCard = new RoundPanel();
                _thinkCard.Radius = 10;
                _thinkCard.FillColor = Palette.ThinkBg;
                _thinkCard.BorderColor = Palette.BorderSubtle;
                _thinkCard.BorderWidth = 1f;
                _thinkCard.Visible = false;
                _card.Controls.Add(_thinkCard);

                _thinkBox = MakeRichBox(Palette.ThinkBg, Palette.Muted);
                _thinkBox.Font = UiFonts.Small;
                _thinkBox.Visible = true;
                _thinkCard.Controls.Add(_thinkBox);

                _bodyBox = MakeRichBox(Palette.CanvasBg, Palette.InkBody);
                _card.Controls.Add(_bodyBox);

                _footerRow = new Panel();
                _footerRow.BackColor = Palette.CanvasBg;
                _footerRow.Height = 26;
                _card.Controls.Add(_footerRow);

                _btnCopy = new IconButton(UiIcon.Copy, 24);
                _btnCopy.Location = new Point(0, 1);
                _btnCopy.Click += delegate
                {
                    if (!string.IsNullOrEmpty(Msg.Content))
                    {
                        Clipboard.SetText(Msg.Content);
                        _btnCopy.LeftIcon = UiIcon.Check; _btnCopy.IconColor = Palette.Ink; _btnCopy.Invalidate();
                        _copyResetTimer.Stop(); _copyResetTimer.Start();
                    }
                };
                _footerRow.Controls.Add(_btnCopy);

                _copyResetTimer = new System.Windows.Forms.Timer();
                _copyResetTimer.Interval = 1200;
                _copyResetTimer.Tick += delegate { _copyResetTimer.Stop(); _btnCopy.LeftIcon = UiIcon.Copy; _btnCopy.IconColor = Palette.Muted; _btnCopy.Invalidate(); };

                _usagePill = new UsagePill();
                _usagePill.PreferAbove = true;
                _usagePill.Visible = false;
                _usagePill.DataProvider = BuildUsageData;
                _footerRow.Controls.Add(_usagePill);

                _lblTimeMeta = new CleanLabel();
                _lblTimeMeta.Font = UiFonts.Tiny;
                _lblTimeMeta.ForeColor = Palette.Subtle;
                _lblTimeMeta.Height = 24;
                _footerRow.Controls.Add(_lblTimeMeta);

                UpdateContent(false);
            }
        }

        public void SetUsageVisible(bool visible) { _showUsage = visible; if (Msg.Role == "assistant") { RefreshFooter(); LayoutFooterControls(); } }

        private Tuple<string, string, List<UsageRow>> BuildUsageData()
        {
            long total = (long)Msg.PromptTokens + (long)Msg.CompletionTokens;
            long uncached = Math.Max(0, (long)Msg.PromptTokens - (long)Msg.CachedTokens);
            double hit = Msg.PromptTokens > 0 ? (Msg.CachedTokens * 100.0 / Msg.PromptTokens) : 0.0;
            List<UsageRow> rows = new List<UsageRow>();
            rows.Add(new UsageRow("模型", string.IsNullOrEmpty(Msg.ModelName) ? "LoomC" : Msg.ModelName));
            rows.Add(new UsageRow("缓存命中", string.Format("{0:0.00}%", hit)));
            rows.Add(new UsageRow("未缓存输入", string.Format("{0:N0} tok", uncached)));
            rows.Add(new UsageRow("缓存读取", string.Format("{0:N0} tok", Msg.CachedTokens)));
            rows.Add(new UsageRow("输出", string.Format("{0:N0} tok", Msg.CompletionTokens)));
            if (Msg.DecodeTps > 0) rows.Add(new UsageRow("生成速度", string.Format("{0:0.0} tok/s", Msg.DecodeTps)));
            return Tuple.Create("本轮用量", string.Format("{0:N0} tok", total), rows);
        }

        private RichTextBox MakeRichBox(Color bg, Color fg)
        {
            RichTextBox rtb = new RichTextBox();
            rtb.BorderStyle = BorderStyle.None;
            rtb.ReadOnly = true;
            rtb.ScrollBars = RichTextBoxScrollBars.None;
            rtb.BackColor = bg; rtb.ForeColor = fg;
            rtb.Font = UiFonts.Body;
            rtb.DetectUrls = false;
            rtb.WordWrap = true;
            rtb.TabStop = false;
            return rtb;
        }

        private void RenderPlain(RichTextBox box, string text)
        {
            Native.SendMessage(box.Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            box.Clear(); box.SelectionFont = UiFonts.Body; box.SelectionColor = Palette.Ink; box.AppendText(text ?? "");
            Native.SendMessage(box.Handle, Native.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
            box.Invalidate();
        }

        public void UpdateContent(bool streaming)
        {
            if (Msg.Role == "user") return;
            _streaming = streaming;

            if (!string.IsNullOrEmpty(Msg.StatusBadge))
            {
                _hdrBadge.Text = Msg.StatusBadge;
                _hdrBadge.FitWidth(48, 9);
                _hdrBadge.Visible = true;
                if (Msg.StatusBadge == "DONE") { _hdrBadge.FillColor = Palette.Surface; _hdrBadge.TextColor = Palette.InkBody; }
                else if (Msg.StatusBadge == "NEED_INPUT") { _hdrBadge.FillColor = Palette.AmberFill; _hdrBadge.TextColor = Palette.AmberText; }
                else { _hdrBadge.FillColor = Palette.RedFill; _hdrBadge.TextColor = Palette.RedText; }
            }
            else _hdrBadge.Visible = false;

            bool hasThink = !string.IsNullOrEmpty(Msg.Reasoning);
            _thinkToggle.Visible = hasThink;
            if (hasThink)
            {
                _thinkToggle.LeftIcon = Msg.ThinkingExpanded ? UiIcon.ChevronDown : UiIcon.ChevronRight;
                string label = streaming && string.IsNullOrEmpty(Msg.Content) ? "思考中…" : "思考过程";
                _thinkToggle.Text = string.Format("{0} · {1} 字", label, Msg.Reasoning.Length);
                _thinkCard.Visible = Msg.ThinkingExpanded;
                if (Msg.ThinkingExpanded)
                {
                    if (streaming) _thinkBox.Text = Msg.Reasoning;
                    else
                    {
                        Native.SendMessage(_thinkBox.Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                        _thinkBox.Text = Msg.Reasoning;
                        Native.SendMessage(_thinkBox.Handle, Native.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                        _thinkBox.Invalidate();
                    }
                }
            }
            else _thinkCard.Visible = false;

            if (streaming) { _bodyBox.Font = UiFonts.Body; _bodyBox.ForeColor = Palette.InkBody; _bodyBox.Text = Msg.Content ?? ""; }
            else RenderMarkdown(_bodyBox, Msg.Content ?? "");
            RefreshFooter();
        }

        private void RefreshFooter()
        {
            if (_footerRow == null) return;
            long total = (long)Msg.PromptTokens + (long)Msg.CompletionTokens;
            bool showPill = _showUsage && total > 0 && !_streaming;
            _usagePill.Visible = showPill;
            if (showPill) _usagePill.Text = "用量 " + TokenSavingsSummary.FormatK(total) + " tok";
            _btnCopy.Visible = !_streaming && !string.IsNullOrEmpty(Msg.Content);
            _lblTimeMeta.Text = _streaming ? (Msg.Meta ?? "") : (Msg.TimeStr ?? "");
        }

        private void LayoutFooterControls()
        {
            if (_footerRow == null) return;
            long total = (long)Msg.PromptTokens + (long)Msg.CompletionTokens;
            bool showCopy = !_streaming && !string.IsNullOrEmpty(Msg.Content);
            bool showPill = _showUsage && total > 0 && !_streaming;
            int x = 0;
            if (showCopy) { _btnCopy.Location = new Point(x, 1); x += _btnCopy.Width + 6; }
            if (showPill) { _usagePill.Location = new Point(x, 1); x += _usagePill.Width + 8; }
            _lblTimeMeta.Location = new Point(x + 2, 1);
            _lblTimeMeta.Size = new Size(Math.Max(60, _footerRow.Width - x - 4), 24);
        }

        private void RenderMarkdown(RichTextBox box, string text)
        {
            Native.SendMessage(box.Handle, Native.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            box.Clear();
            string[] lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            bool inCode = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.TrimStart().StartsWith("```"))
                {
                    inCode = !inCode;
                    if (inCode)
                    {
                        string lang = line.Trim().Substring(3).Trim();
                        if (lang.Length > 0) { box.SelectionFont = UiFonts.Tiny; box.SelectionColor = Palette.Muted; box.SelectionBackColor = Palette.CodeBg; box.AppendText(lang + "\n"); }
                    }
                    else { box.SelectionBackColor = Palette.CanvasBg; box.AppendText("\n"); }
                    continue;
                }
                if (inCode) { box.SelectionFont = UiFonts.Code; box.SelectionColor = Palette.Ink; box.SelectionBackColor = Palette.CodeBg; box.AppendText(line + (i < lines.Length - 1 ? "\n" : "")); continue; }
                box.SelectionBackColor = Palette.CanvasBg;
                string trim = line.TrimStart();
                if (trim.StartsWith("### ") || trim.StartsWith("## ") || trim.StartsWith("# "))
                {
                    int idx = trim.IndexOf(' ');
                    box.SelectionFont = UiFonts.Heading; box.SelectionColor = Palette.Ink;
                    box.AppendText((idx > 0 ? trim.Substring(idx + 1) : trim) + (i < lines.Length - 1 ? "\n" : ""));
                    continue;
                }
                AppendInlineFormatted(box, line);
                if (i < lines.Length - 1) box.AppendText("\n");
            }
            box.SelectionBackColor = Palette.CanvasBg;
            Native.SendMessage(box.Handle, Native.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
            box.Invalidate();
        }

        private void AppendInlineFormatted(RichTextBox box, string line)
        {
            int pos = 0;
            while (pos < line.Length)
            {
                int bIdx = line.IndexOf("**", pos, StringComparison.Ordinal);
                int cIdx = line.IndexOf('`', pos);
                int next = -1; bool isCode = false;
                if (bIdx >= 0 && (cIdx < 0 || bIdx < cIdx)) { next = bIdx; isCode = false; }
                else if (cIdx >= 0) { next = cIdx; isCode = true; }
                if (next < 0) { box.SelectionFont = UiFonts.Body; box.SelectionColor = Palette.InkBody; box.SelectionBackColor = Palette.CanvasBg; box.AppendText(line.Substring(pos)); break; }
                if (next > pos) { box.SelectionFont = UiFonts.Body; box.SelectionColor = Palette.InkBody; box.SelectionBackColor = Palette.CanvasBg; box.AppendText(line.Substring(pos, next - pos)); }
                if (isCode)
                {
                    int end = line.IndexOf('`', next + 1);
                    if (end > next) { box.SelectionFont = UiFonts.Code; box.SelectionColor = Palette.Ink; box.SelectionBackColor = Palette.CodeBg; box.AppendText(line.Substring(next + 1, end - next - 1)); box.SelectionBackColor = Palette.CanvasBg; pos = end + 1; continue; }
                }
                else
                {
                    int end = line.IndexOf("**", next + 2, StringComparison.Ordinal);
                    if (end > next + 2) { box.SelectionFont = UiFonts.Bold; box.SelectionColor = Palette.Ink; box.SelectionBackColor = Palette.CanvasBg; box.AppendText(line.Substring(next + 2, end - next - 2)); pos = end + 2; continue; }
                }
                box.SelectionFont = UiFonts.Body; box.SelectionColor = Palette.InkBody; box.SelectionBackColor = Palette.CanvasBg; box.AppendText(line.Substring(next, 1)); pos = next + 1;
            }
        }

        private int MeasureRichHeight(RichTextBox box, int width)
        {
            if (width < 60) width = 60;
            box.Width = width;
            int len = box.TextLength;
            if (len == 0) return 22;
            Point pt = box.GetPositionFromCharIndex(len - 1);
            return Math.Max(22, pt.Y + (int)Math.Ceiling(box.Font.GetHeight()) + 9);
        }

        public void LayoutForWidth(int containerWidth)
        {
            int colWidth = Math.Min(760, Math.Max(360, containerWidth - 56));
            int colLeft = Math.Max(24, (containerWidth - colWidth) / 2);
            Width = containerWidth;

            if (Msg.Role == "user")
            {
                int maxBubbleW = (int)(colWidth * 0.78);
                int textMaxW = Math.Max(80, maxBubbleW - 36);
                string content = Msg.Content ?? "";
                int singleW = UiText.MeasureSize(content.Replace("\r", "").Replace("\n", ""), UiFonts.Body).Width;
                bool multiLine = content.Contains("\n") || singleW > textMaxW;
                int bubbleW = multiLine ? maxBubbleW : Math.Min(maxBubbleW, Math.Max(72, singleW + 48));
                _bodyBox.Location = new Point(16, 10);
                int bh = MeasureRichHeight(_bodyBox, bubbleW - 32);
                _bodyBox.Size = new Size(bubbleW - 32, bh);
                _card.Size = new Size(bubbleW, bh + 18);
                _card.Location = new Point(colLeft + colWidth - bubbleW, 2);
                Height = _card.Height + 6;
            }
            else
            {
                _card.Location = new Point(colLeft, 2); _card.Width = colWidth;
                bool hasBadge = !string.IsNullOrEmpty(Msg.StatusBadge);
                if (hasBadge) _hdrBadge.Location = new Point(_hdrName.Right + 6, 3);
                int y = 28, contentX = 28, contentW = colWidth - contentX;
                bool hasThink = !string.IsNullOrEmpty(Msg.Reasoning);
                if (hasThink)
                {
                    _thinkToggle.Location = new Point(contentX, y); _thinkToggle.Width = Math.Min(210, contentW); y += _thinkToggle.Height + 6;
                    if (Msg.ThinkingExpanded)
                    {
                        _thinkCard.Location = new Point(contentX, y);
                        _thinkCard.Width = contentW;
                        _thinkBox.Location = new Point(10, 7);
                        int th = MeasureRichHeight(_thinkBox, contentW - 20);
                        _thinkBox.Size = new Size(contentW - 20, th);
                        _thinkCard.Height = th + 14;
                        y += _thinkCard.Height + 8;
                    }
                }
                _bodyBox.Location = new Point(contentX, y);
                int bh = MeasureRichHeight(_bodyBox, contentW);
                _bodyBox.Size = new Size(contentW, bh); y += bh + 4;
                bool showFooter = !string.IsNullOrEmpty(Msg.Content) || _streaming;
                _footerRow.Visible = showFooter;
                if (showFooter) { _footerRow.Location = new Point(contentX - 4, y); _footerRow.Width = contentW + 4; LayoutFooterControls(); y += _footerRow.Height + 2; }
                _card.Height = y; Height = y + 6;
            }
        }
    }

    class MainForm : Form
    {
        private BackendProfile _backend;
        private string _liveJobsDir;
        private string BaseUrl { get { return _backend != null ? _backend.BaseUrl : "http://127.0.0.1:11434"; } }
        private string ModelAlias { get { return _backend != null ? _backend.ModelAlias : "auto"; } }
        private string StartCmd { get { return _backend != null ? _backend.StartCmd : ""; } }
        private string StopCmd { get { return _backend != null ? _backend.StopCmd : ""; } }
        private bool HasBasaltConfig
        {
            get { return _backend != null && _backend.Engine == "basalt" && !string.IsNullOrEmpty(_backend.ConfigPath) && File.Exists(_backend.ConfigPath); }
        }
        private string _startupTab = "";
        private string _startupJobId = "";
        private string _liveModelName = "";
        private DateTime _lastNvidiaCheckUtc = DateTime.MinValue;
        private bool _nvidiaUnavailable = false;

        private static readonly string WorkerSystemPrompt =
            "You are a local worker (coding / QA contractor) executing ONE bounded work order assigned by a supervising AI orchestrator or human. " +
            "Follow the work order strictly: goal, inputs, constraints, acceptance criteria, output format. Deliverables go first in fenced code blocks.\n\n" +
            "RESPONSE PROTOCOL: end with a short structured receipt on separate lines:\n" +
            "STATUS: DONE | BLOCKED | NEED_INPUT\n" +
            "SUMMARY: 1-2 sentences\nCHANGES: files or sections\nCHECKS: self-checks\nUNCERTAINTY: assumptions or 'none'.\n" +
            "For casual greetings, reply briefly and naturally without a receipt. Reply in the language of the task.";

        private static readonly string PlanSuffix =
            "\n\nPLAN STAGE: Do NOT produce final deliverables yet. Restate understanding, list concrete steps, risks, and open questions, and end with STATUS: NEED_INPUT.";

        private static readonly string TaskTemplate =
            "目标：\r\n约束：\r\n验收标准：\r\n输出格式：\r\n失败策略：列出假设继续；缺关键信息返回 NEED_INPUT。";

        private static readonly Regex StatusRe = new Regex(@"(?im)^\s*[\*#>\-\s]*STATUS\s*\**\s*[:：]\s*\**\s*(DONE|BLOCKED|NEED_INPUT)\b");

        private HttpClient _http;
        private JavaScriptSerializer _json;
        private string _apiKey = "";

        // Unified Outer Shell
        private Panel _winBar;
        private CleanLabel _lblBrandTitle;
        private CleanLabel _lblBrandSub;
        private PillButton _btnMin, _btnMax, _btnClose;
        private Panel _sidebar;
        private Panel _sheetHost;
        private RoundPanel _sheet;
        private Panel _topBar;
        private FlowLayoutPanel _chatFlow;
        private Panel _composerHost;
        private RoundPanel _composerCard;
        private TextBox _inputBox;
        private CleanLabel _placeholder;
        private PillButton _sendBtn;

        // Sidebar widgets (flat on #F4F4F5 — zero white box!)
        private CleanLabel _lblStatus;
        private CleanLabel _lblSpeed;
        private CleanLabel _lblVramVal;
        private SlimProgress _barVram;
        private CleanLabel _lblRamVal;
        private SlimProgress _barRam;
        private SegmentedControl _tabs;
        private HierarchyTreeView _historyTree;
        private HierarchyTreeView _jobsTree;
        private Panel _sideFoot;
        private PillButton _btnPower;
        private IconButton _btnSettings;

        // Sheet header widgets
        private CleanLabel _lblSessionTitle;
        private BreadcrumbBar _topBreadcrumb;
        private UsagePill _topUsagePill;
        private ModernDropdown _ddEffort;
        private PillButton _btnCtxPlugin;
        private PillButton _btnBackendSwitch;

        // Composer footer
        private CleanLabel _lblAttachInfo;
        private CleanLabel _lblFootStatus;

        // 3-Level Agent Workspace
        private AgentWorkspacePanel _agentWorkspace;
        private bool _viewingJobsTab = false;
        private List<JobSummary> _jobSummaries = new List<JobSummary>();
        private List<ProjectGroupNode> _projectGroups = new List<ProjectGroupNode>();
        private Dictionary<string, object> _nodeLookup = new Dictionary<string, object>();
        private Dictionary<string, ConversationGroupNode> _jobParentConv = new Dictionary<string, ConversationGroupNode>();
        private HashSet<string> _expandedNodes = new HashSet<string>();
        private bool _hasAutoExpanded = false;
        private string _selectedNodeId = null;
        private FileSystemWatcher _jobsWatcher;
        private System.Windows.Forms.Timer _jobsDebounceTimer;
        private System.Windows.Forms.Timer _jobsActiveFallbackTimer;
        private FileSystemWatcher _focusWatcher;
        private System.Windows.Forms.Timer _focusDebounceTimer;

        // State
        private ContextConfig _ctxCfg;
        private ConsolePrefs _prefs;
        private bool _pendingRestartForCtx = false;
        private List<SessionRecord> _sessions = new List<SessionRecord>();
        private SessionRecord _currentSession;
        private List<string> _attachedFiles = new List<string>();
        private string _pendingPlanText = null;
        private string _pendingPlanTask = null;
        private CancellationTokenSource _cts = null;
        private bool _isGenerating = false;
        private bool _serverLoaded = false;
        private bool _booting = false;
        private System.Windows.Forms.Timer _pollTimer;
        private bool _polling = false;

        public MainForm() : this("", "") { }

        public MainForm(string startupTab, string startupJobId)
        {
            _startupTab = startupTab ?? "";
            _startupJobId = startupJobId ?? "";

            _json = new JavaScriptSerializer();
            _json.MaxJsonLength = 32 * 1024 * 1024;
            HttpClientHandler handler = new HttpClientHandler();
            handler.UseProxy = false; handler.Proxy = null;
            _http = new HttpClient(handler); _http.Timeout = TimeSpan.FromMinutes(20);

            Directory.CreateDirectory(AppPaths.DataDir);
            Directory.CreateDirectory(AppPaths.HistoryDir);
            Directory.CreateDirectory(AppPaths.LiveDir);
            BackendRegistry.BootstrapIfMissing();

            _backend = BackendRegistry.LoadActive();
            _liveJobsDir = BackendRegistry.GetLiveJobsDir();
            _apiKey = BackendRegistry.ResolveApiKey(_backend);
            Directory.CreateDirectory(_liveJobsDir);

            ContextConfigStore.SetConfigPath(_backend.ConfigPath);
            _ctxCfg = ContextConfigStore.Load();
            _prefs = ConsolePrefs.Load();

            DoubleBuffered = true;
            BuildUi();
            ApplyBackendChrome();
            LoadSessions();
            if (_sessions.Count == 0) CreateNewSession(false);
            else SelectSession(_sessions[0]);

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = 2500;
            _pollTimer.Tick += async delegate { await PollStatusAsync(); };
            SetupJobsWatcher();
            SetupFocusWatcher();
        }

        // ---- Unified Seamless Outer Shell (WM_NCCALCSIZE + WM_NCHITTEST + Win11 DWM) ----
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.EnableDwmShadowAndRound(Handle, Palette.Border);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                if (WindowState == FormWindowState.Maximized)
                {
                    Native.NCCALCSIZE_PARAMS ncsp = (Native.NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(Native.NCCALCSIZE_PARAMS));
                    int pad = Native.GetSystemMetrics(Native.SM_CXSIZEFRAME) + Native.GetSystemMetrics(Native.SM_CXPADDEDBORDER);
                    ncsp.rgrc0.Left += pad;
                    ncsp.rgrc0.Top += pad;
                    ncsp.rgrc0.Right -= pad;
                    ncsp.rgrc0.Bottom -= pad;
                    Marshal.StructureToPtr(ncsp, m.LParam, false);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == Native.WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if (WindowState == FormWindowState.Normal)
                {
                    int x = (short)((int)m.LParam & 0xFFFF);
                    int y = (short)(((int)m.LParam >> 16) & 0xFFFF);
                    Point pt = PointToClient(new Point(x, y));
                    const int grip = 6;
                    bool l = pt.X < grip, r = pt.X >= ClientSize.Width - grip;
                    bool t = pt.Y < grip, b = pt.Y >= ClientSize.Height - grip;
                    if (t && l) { m.Result = (IntPtr)Native.HTTOPLEFT; return; }
                    if (t && r) { m.Result = (IntPtr)Native.HTTOPRIGHT; return; }
                    if (b && l) { m.Result = (IntPtr)Native.HTBOTTOMLEFT; return; }
                    if (b && r) { m.Result = (IntPtr)Native.HTBOTTOMRIGHT; return; }
                    if (l) { m.Result = (IntPtr)Native.HTLEFT; return; }
                    if (r) { m.Result = (IntPtr)Native.HTRIGHT; return; }
                    if (t) { m.Result = (IntPtr)Native.HTTOP; return; }
                    if (b) { m.Result = (IntPtr)Native.HTBOTTOM; return; }
                }
                return;
            }
            base.WndProc(ref m);
        }

        private void DragWindowFromControl(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            const int WM_NCLBUTTONDOWN = 0x00A1;
            Native.ReleaseCapture();
            Native.SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
        }

        private void SetupFocusWatcher()
        {
            _focusDebounceTimer = new System.Windows.Forms.Timer();
            _focusDebounceTimer.Interval = 60;
            _focusDebounceTimer.Tick += delegate { _focusDebounceTimer.Stop(); HandleFocusSignal(); };
            try
            {
                string dir = Path.GetDirectoryName(AppPaths.FocusSignalPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                    _focusWatcher = new FileSystemWatcher(dir, Path.GetFileName(AppPaths.FocusSignalPath));
                    _focusWatcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                    FileSystemEventHandler trig = delegate
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        try { BeginInvoke((MethodInvoker)delegate { if (_focusDebounceTimer != null) { _focusDebounceTimer.Stop(); _focusDebounceTimer.Start(); } }); } catch { }
                    };
                    RenamedEventHandler rtrig = delegate
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        try { BeginInvoke((MethodInvoker)delegate { if (_focusDebounceTimer != null) { _focusDebounceTimer.Stop(); _focusDebounceTimer.Start(); } }); } catch { }
                    };
                    _focusWatcher.Created += trig; _focusWatcher.Changed += trig; _focusWatcher.Renamed += rtrig;
                    _focusWatcher.EnableRaisingEvents = true;
                }
            }
            catch { }
        }

        private void HandleFocusSignal()
        {
            try
            {
                if (!File.Exists(AppPaths.FocusSignalPath)) return;
                string raw = File.ReadAllText(AppPaths.FocusSignalPath, Encoding.UTF8);
                Dictionary<string, object> d = _json.Deserialize<Dictionary<string, object>>(raw);
                string tab = (d != null && d.ContainsKey("tab") && d["tab"] != null) ? d["tab"].ToString() : "jobs";
                string jobId = (d != null && d.ContainsKey("job_id") && d["job_id"] != null) ? d["job_id"].ToString() : "";

                if (WindowState == FormWindowState.Minimized) Native.ShowWindow(Handle, Native.SW_RESTORE);
                bool prevTop = TopMost;
                TopMost = true;
                Activate();
                Native.SetForegroundWindow(Handle);
                TopMost = prevTop;

                if (string.Equals(tab, "jobs", StringComparison.OrdinalIgnoreCase))
                {
                    SwitchSidebarTab(true);
                    if (!string.IsNullOrEmpty(jobId)) SelectWorkspaceNode("job:" + jobId, true);
                }
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_btnMax != null)
            {
                _btnMax.LeftIcon = (WindowState == FormWindowState.Maximized) ? UiIcon.WinRestore : UiIcon.WinMax;
                _btnMax.Invalidate();
            }
            LayoutWinBar();
        }

        private void SetupJobsWatcher()
        {
            _jobsDebounceTimer = new System.Windows.Forms.Timer();
            _jobsDebounceTimer.Interval = 200;
            _jobsDebounceTimer.Tick += delegate { _jobsDebounceTimer.Stop(); RefreshAgentJobs(false); };
            _jobsActiveFallbackTimer = new System.Windows.Forms.Timer();
            _jobsActiveFallbackTimer.Interval = 1000;
            _jobsActiveFallbackTimer.Tick += delegate { RefreshAgentJobs(false); };
            try
            {
                _jobsWatcher = new FileSystemWatcher(_liveJobsDir, "*.json");
                _jobsWatcher.IncludeSubdirectories = false;
                _jobsWatcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                FileSystemEventHandler trig = delegate
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    try { BeginInvoke((MethodInvoker)delegate { if (_jobsDebounceTimer != null) { _jobsDebounceTimer.Stop(); _jobsDebounceTimer.Start(); } }); } catch { }
                };
                RenamedEventHandler rtrig = delegate
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    try { BeginInvoke((MethodInvoker)delegate { if (_jobsDebounceTimer != null) { _jobsDebounceTimer.Stop(); _jobsDebounceTimer.Start(); } }); } catch { }
                };
                _jobsWatcher.Created += trig; _jobsWatcher.Changed += trig; _jobsWatcher.Deleted += trig; _jobsWatcher.Renamed += rtrig;
                _jobsWatcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        private void BuildUi()
        {
            Text = "LoomC";
            Size = new Size(1180, 770);
            MinimumSize = new Size(880, 580);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            BackColor = Palette.ShellBg;
            Font = UiFonts.Body;
            KeyPreview = true;
            AllowDrop = true;

            if (File.Exists(AppPaths.IconPath)) { try { Icon = new Icon(AppPaths.IconPath); } catch { } }
            else { try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { } }

            // ---- Integrated Unified Top Shell Strip (_winBar — identical #F4F4F5 to sidebar & frame!) ----
            _winBar = new Panel();
            _winBar.Dock = DockStyle.Top;
            _winBar.Height = 38;
            _winBar.BackColor = Palette.ShellBg;
            _winBar.MouseDown += DragWindowFromControl;
            _winBar.DoubleClick += delegate { ToggleMaximize(); };
            _winBar.Resize += delegate { LayoutWinBar(); };
            Controls.Add(_winBar);

            BrandAvatarBox logo = new BrandAvatarBox();
            logo.Size = new Size(22, 22);
            logo.Location = new Point(13, 8);
            logo.Cursor = Cursors.Hand;
            logo.Click += async delegate { await OpenBackendManagerAsync(); };
            _winBar.Controls.Add(logo);

            _lblBrandTitle = new CleanLabel();
            _lblBrandTitle.Text = "LoomC";
            _lblBrandTitle.Font = UiFonts.SmallBold;
            _lblBrandTitle.ForeColor = Palette.Ink;
            _lblBrandTitle.Location = new Point(42, 9);
            _lblBrandTitle.Size = new Size(56, 20);
            _lblBrandTitle.Cursor = Cursors.Hand;
            _lblBrandTitle.MouseDown += DragWindowFromControl;
            _lblBrandTitle.DoubleClick += async delegate { await OpenBackendManagerAsync(); };
            _winBar.Controls.Add(_lblBrandTitle);

            _lblBrandSub = new CleanLabel();
            _lblBrandSub.Text = FormatBrandSubtitle();
            _lblBrandSub.Font = UiFonts.Tiny;
            _lblBrandSub.ForeColor = Palette.Muted;
            _lblBrandSub.Location = new Point(170, 10);
            _lblBrandSub.Size = new Size(220, 19);
            _lblBrandSub.MouseDown += DragWindowFromControl;
            _winBar.Controls.Add(_lblBrandSub);

            _btnMin = MakeCaptionBtn(UiIcon.WinMin, Palette.ShellHover, Palette.ShellActive, Palette.Ink);
            _btnMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            _winBar.Controls.Add(_btnMin);

            _btnMax = MakeCaptionBtn(UiIcon.WinMax, Palette.ShellHover, Palette.ShellActive, Palette.Ink);
            _btnMax.Click += delegate { ToggleMaximize(); };
            _winBar.Controls.Add(_btnMax);

            _btnClose = MakeCaptionBtn(UiIcon.Close, Palette.CloseHover, Color.FromArgb(196, 15, 30), Color.White);
            _btnClose.Click += delegate { Close(); };
            _winBar.Controls.Add(_btnClose);

            // ---- Flat Left Sidebar (ZERO seam into _winBar, #F4F4F5!) ----
            _sidebar = new Panel();
            _sidebar.Dock = DockStyle.Left;
            _sidebar.Width = 242;
            _sidebar.BackColor = Palette.ShellBg;
            _sidebar.Resize += delegate { LayoutSidebarLists(); };
            Controls.Add(_sidebar);
            _sidebar.BringToFront();

            PillButton btnNew = new PillButton();
            btnNew.Text = "新对话";
            btnNew.LeftIcon = UiIcon.Plus;
            btnNew.IconSize = 13; btnNew.IconGap = 6;
            btnNew.Font = UiFonts.SmallBold;
            btnNew.Radius = 9;
            btnNew.FillColor = Palette.Primary;
            btnNew.HoverColor = Palette.PrimaryHover;
            btnNew.PressColor = Palette.PrimaryPress;
            btnNew.BorderColor = Color.Transparent;
            btnNew.TextColor = Color.White;
            btnNew.Location = new Point(14, 6);
            btnNew.Size = new Size(214, 34);
            btnNew.Click += delegate { if (!_isGenerating) { if (_viewingJobsTab) SwitchSidebarTab(false); CreateNewSession(true); } };
            _sidebar.Controls.Add(btnNew);

            // Flat Telemetry Section (directly on #F4F4F5 — NO white bordered box!)
            _lblStatus = new CleanLabel();
            _lblStatus.LeftIcon = UiIcon.Dot; _lblStatus.IconSize = 7; _lblStatus.IconGap = 6;
            _lblStatus.IconColor = Palette.Subtle;
            _lblStatus.Text = "检测中";
            _lblStatus.Font = UiFonts.SmallBold; _lblStatus.ForeColor = Palette.Ink;
            _lblStatus.Location = new Point(16, 52); _lblStatus.Size = new Size(108, 18);
            _sidebar.Controls.Add(_lblStatus);

            _lblSpeed = new CleanLabel();
            _lblSpeed.Text = ""; _lblSpeed.Font = UiFonts.Tiny; _lblSpeed.ForeColor = Palette.Muted;
            _lblSpeed.HAlign = StringAlignment.Far;
            _lblSpeed.Location = new Point(124, 52); _lblSpeed.Size = new Size(102, 18);
            _sidebar.Controls.Add(_lblSpeed);

            CleanLabel lblVk = new CleanLabel();
            lblVk.Text = "显存"; lblVk.Font = UiFonts.Tiny; lblVk.ForeColor = Palette.Muted;
            lblVk.Location = new Point(16, 76); lblVk.Size = new Size(42, 15);
            _sidebar.Controls.Add(lblVk);

            _lblVramVal = new CleanLabel();
            _lblVramVal.Text = "—"; _lblVramVal.Font = UiFonts.Tiny; _lblVramVal.ForeColor = Palette.InkBody;
            _lblVramVal.HAlign = StringAlignment.Far;
            _lblVramVal.Location = new Point(62, 76); _lblVramVal.Size = new Size(164, 15);
            _sidebar.Controls.Add(_lblVramVal);

            _barVram = new SlimProgress();
            _barVram.Location = new Point(16, 94); _barVram.Size = new Size(210, 3);
            _barVram.BarColor = Palette.Primary;
            _sidebar.Controls.Add(_barVram);

            CleanLabel lblRk = new CleanLabel();
            lblRk.Text = "内存"; lblRk.Font = UiFonts.Tiny; lblRk.ForeColor = Palette.Muted;
            lblRk.Location = new Point(16, 106); lblRk.Size = new Size(42, 15);
            _sidebar.Controls.Add(lblRk);

            _lblRamVal = new CleanLabel();
            _lblRamVal.Text = "—"; _lblRamVal.Font = UiFonts.Tiny; _lblRamVal.ForeColor = Palette.InkBody;
            _lblRamVal.HAlign = StringAlignment.Far;
            _lblRamVal.Location = new Point(62, 106); _lblRamVal.Size = new Size(164, 15);
            _sidebar.Controls.Add(_lblRamVal);

            _barRam = new SlimProgress();
            _barRam.Location = new Point(16, 124); _barRam.Size = new Size(210, 3);
            _barRam.BarColor = Palette.Muted;
            _sidebar.Controls.Add(_barRam);

            Panel hwDiv = new Panel();
            hwDiv.BackColor = Palette.Border;
            hwDiv.Location = new Point(14, 139); hwDiv.Size = new Size(214, 1);
            _sidebar.Controls.Add(hwDiv);

            _tabs = new SegmentedControl();
            _tabs.LeftText = "对话"; _tabs.RightText = "工单";
            _tabs.Location = new Point(14, 150); _tabs.Size = new Size(214, 30);
            _tabs.SelectedIndexChanged += delegate { SwitchSidebarTab(_tabs.SelectedIndex == 1); };
            _sidebar.Controls.Add(_tabs);

            // Flat single-row footer (Power + UNIQUE Settings gear icon)
            _sideFoot = new Panel();
            _sideFoot.Dock = DockStyle.Bottom;
            _sideFoot.Height = 46;
            _sideFoot.BackColor = Palette.ShellBg;
            _sideFoot.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Palette.Border, 1f))
                    e.Graphics.DrawLine(p, 14, 0, _sideFoot.Width - 14, 0);
            };
            _sidebar.Controls.Add(_sideFoot);

            _btnPower = new PillButton();
            _btnPower.Text = "启动服务";
            _btnPower.LeftIcon = UiIcon.Power; _btnPower.IconSize = 13;
            _btnPower.Font = UiFonts.Small; _btnPower.Radius = 8;
            _btnPower.FillColor = Color.Transparent; _btnPower.HoverColor = Palette.ShellHover; _btnPower.PressColor = Palette.ShellActive;
            _btnPower.BorderColor = Color.Transparent;
            _btnPower.TextColor = Palette.InkBody;
            _btnPower.Location = new Point(12, 8); _btnPower.Size = new Size(182, 30);
            _btnPower.HAlign = StringAlignment.Near; _btnPower.PaddingX = 10;
            _btnPower.Click += async delegate { await TogglePowerAsync(); };
            _sideFoot.Controls.Add(_btnPower);

            _btnSettings = new IconButton(UiIcon.Gear, 30);
            _btnSettings.Radius = 8;
            _btnSettings.FillColor = Color.Transparent;
            _btnSettings.HoverColor = Palette.ShellHover;
            _btnSettings.PressColor = Palette.ShellActive;
            _btnSettings.BorderColor = Color.Transparent;
            _btnSettings.Location = new Point(198, 8); _btnSettings.Size = new Size(30, 30);
            _btnSettings.Click += async delegate { await OpenSettingsDialogAsync(); };
            _sideFoot.Controls.Add(_btnSettings);

            _historyTree = new HierarchyTreeView();
            _historyTree.RowHeight = 32; _historyTree.IndentPx = 0;
            _historyTree.BgColor = Palette.ShellBg; _historyTree.EmptyText = "暂无对话";
            _historyTree.ItemSelected += delegate(TreeItem item)
            {
                SessionRecord rec = item.Tag as SessionRecord;
                if (rec != null && !_isGenerating) { SaveCurrentSession(); SelectSession(rec); }
            };
            _sidebar.Controls.Add(_historyTree);

            _jobsTree = new HierarchyTreeView();
            _jobsTree.RowHeight = 28; _jobsTree.IndentPx = 12;
            _jobsTree.BgColor = Palette.ShellBg; _jobsTree.EmptyText = "暂无工单";
            _jobsTree.Visible = false;
            _jobsTree.ExpandToggled += delegate(TreeItem item)
            {
                if (_expandedNodes.Contains(item.Id)) _expandedNodes.Remove(item.Id);
                else _expandedNodes.Add(item.Id);
                RebuildJobsTree();
            };
            _jobsTree.ItemSelected += delegate(TreeItem item) { SelectWorkspaceNode(item.Id, false); };
            _sidebar.Controls.Add(_jobsTree);
            _sideFoot.BringToFront();

            // ---- Inset Rounded Pure-White Workspace Sheet (Antigravity / Linear Aesthetic!) ----
            _sheetHost = new Panel();
            _sheetHost.Dock = DockStyle.Fill;
            _sheetHost.BackColor = Palette.ShellBg;
            _sheetHost.Padding = new Padding(0, 0, 10, 10);
            Controls.Add(_sheetHost);
            _sheetHost.BringToFront();

            _sheet = new RoundPanel();
            _sheet.Dock = DockStyle.Fill;
            _sheet.Radius = 12;
            _sheet.FillColor = Palette.CanvasBg;
            _sheet.BorderColor = Palette.Border;
            _sheet.BorderWidth = 1f;
            _sheet.Padding = new Padding(2, 9, 2, 9);
            _sheetHost.Controls.Add(_sheet);

            _topBar = new Panel();
            _topBar.Dock = DockStyle.Top;
            _topBar.Height = 40;
            _topBar.BackColor = Palette.CanvasBg;
            _topBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Palette.BorderSubtle, 1f))
                    e.Graphics.DrawLine(p, 0, _topBar.Height - 1, _topBar.Width, _topBar.Height - 1);
            };
            _topBar.Resize += delegate { LayoutTopBar(); };
            _sheet.Controls.Add(_topBar);

            _lblSessionTitle = new CleanLabel();
            _lblSessionTitle.Text = "新对话";
            _lblSessionTitle.Font = UiFonts.Heading;
            _lblSessionTitle.ForeColor = Palette.Ink;
            _lblSessionTitle.Location = new Point(22, 5);
            _lblSessionTitle.Size = new Size(340, 26);
            _topBar.Controls.Add(_lblSessionTitle);

            _topBreadcrumb = new BreadcrumbBar();
            _topBreadcrumb.Location = new Point(18, 4);
            _topBreadcrumb.Size = new Size(460, 28);
            _topBreadcrumb.Visible = false;
            _topBreadcrumb.SegmentClicked += delegate(int idx, object tag)
            {
                string id = tag as string;
                if (!string.IsNullOrEmpty(id)) SelectWorkspaceNode(id, true);
            };
            _topBar.Controls.Add(_topBreadcrumb);

            _topUsagePill = new UsagePill();
            _topUsagePill.PreferAbove = false;
            _topUsagePill.Visible = _prefs.ShowUsage;
            _topUsagePill.DataProvider = BuildGlobalUsageData;
            _topBar.Controls.Add(_topUsagePill);

            _ddEffort = new ModernDropdown();
            _ddEffort.Size = new Size(98, 28);
            _ddEffort.Radius = 8;
            _ddEffort.FillColor = Palette.FlatSurface;
            _ddEffort.BorderColor = Color.Transparent;
            _ddEffort.SetItems(new string[] { "思考: 轻度", "思考: 关闭", "思考: 深度", "思考: 极深" }, _prefs.ReasoningEffortIndex);
            _ddEffort.SelectedIndexChanged += delegate { _prefs.ReasoningEffortIndex = _ddEffort.SelectedIndex; ConsolePrefs.Save(_prefs); };
            _topBar.Controls.Add(_ddEffort);

            _btnCtxPlugin = new PillButton();
            _btnCtxPlugin.Text = ContextConfig.FormatCtxShort(_ctxCfg.MaxContext);
            _btnCtxPlugin.LeftIcon = UiIcon.Sliders; _btnCtxPlugin.IconSize = 13; _btnCtxPlugin.IconGap = 5;
            _btnCtxPlugin.Font = UiFonts.Small; _btnCtxPlugin.Radius = 8;
            _btnCtxPlugin.FillColor = Palette.FlatSurface; _btnCtxPlugin.HoverColor = Palette.SurfaceHover; _btnCtxPlugin.PressColor = Palette.SurfaceActive;
            _btnCtxPlugin.BorderColor = Color.Transparent; _btnCtxPlugin.TextColor = Palette.Ink;
            _btnCtxPlugin.Size = new Size(74, 28);
            _btnCtxPlugin.Click += async delegate { await OpenContextPluginAsync(); };
            _topBar.Controls.Add(_btnCtxPlugin);

            _btnBackendSwitch = new PillButton();
            _btnBackendSwitch.Text = "后端";
            _btnBackendSwitch.LeftIcon = UiIcon.Server; _btnBackendSwitch.IconSize = 12; _btnBackendSwitch.IconGap = 5;
            _btnBackendSwitch.Font = UiFonts.Small; _btnBackendSwitch.Radius = 8;
            _btnBackendSwitch.FillColor = Palette.FlatSurface; _btnBackendSwitch.HoverColor = Palette.SurfaceHover; _btnBackendSwitch.PressColor = Palette.SurfaceActive;
            _btnBackendSwitch.BorderColor = Color.Transparent; _btnBackendSwitch.TextColor = Palette.Ink;
            _btnBackendSwitch.Size = new Size(92, 28);
            _btnBackendSwitch.Visible = false;
            _btnBackendSwitch.Click += async delegate { await OpenBackendManagerAsync(); };
            _topBar.Controls.Add(_btnBackendSwitch);

            // Flat Composer Host
            _composerHost = new Panel();
            _composerHost.Dock = DockStyle.Bottom;
            _composerHost.Height = 114;
            _composerHost.BackColor = Palette.CanvasBg;
            _composerHost.Resize += delegate { LayoutComposer(); };
            _sheet.Controls.Add(_composerHost);

            _composerCard = new RoundPanel();
            _composerCard.Radius = 14;
            _composerCard.FillColor = Palette.FlatSurface;
            _composerCard.BorderColor = Palette.Border;
            _composerCard.BorderWidth = 1f;
            _composerHost.Controls.Add(_composerCard);

            _inputBox = new TextBox();
            _inputBox.Multiline = true; _inputBox.AcceptsReturn = true; _inputBox.AcceptsTab = true;
            _inputBox.BorderStyle = BorderStyle.None;
            _inputBox.BackColor = Palette.FlatSurface; _inputBox.ForeColor = Palette.Ink;
            _inputBox.Font = UiFonts.Input;
            _inputBox.ScrollBars = ScrollBars.None;
            _inputBox.TextChanged += delegate
            {
                _placeholder.Visible = (_inputBox.TextLength == 0);
                int lines = (int)Native.SendMessage(_inputBox.Handle, Native.EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero);
                ScrollBars wantSb = lines > 3 ? ScrollBars.Vertical : ScrollBars.None;
                if (_inputBox.ScrollBars != wantSb) _inputBox.ScrollBars = wantSb;
                RefreshSendButtonLabel();
            };
            _inputBox.GotFocus += delegate
            {
                _composerCard.FillColor = Palette.CanvasBg;
                _composerCard.BorderColor = Palette.BorderStrong;
                _inputBox.BackColor = Palette.CanvasBg;
                _placeholder.BackColor = Palette.CanvasBg;
                _composerCard.Invalidate();
            };
            _inputBox.LostFocus += delegate
            {
                _composerCard.FillColor = Palette.FlatSurface;
                _composerCard.BorderColor = Palette.Border;
                _inputBox.BackColor = Palette.FlatSurface;
                _placeholder.BackColor = Palette.FlatSurface;
                _composerCard.Invalidate();
            };
            _inputBox.KeyDown += async delegate(object s, KeyEventArgs e)
            {
                if (_prefs.EnterToSend && e.KeyCode == Keys.Enter && !e.Shift && !e.Control)
                {
                    // Enter 发送；Shift+Enter 换行；生成过程中按 Enter 不打断回答。
                    e.SuppressKeyPress = true;
                    if (!_isGenerating) await HandleSendOrStopAsync();
                }
            };
            _composerCard.Controls.Add(_inputBox);

            _placeholder = new CleanLabel();
            _placeholder.Text = "输入消息或粘贴任务…";
            _placeholder.Font = UiFonts.Input; _placeholder.ForeColor = Palette.Subtle; _placeholder.BackColor = Palette.FlatSurface;
            _placeholder.Cursor = Cursors.IBeam; _placeholder.Size = new Size(300, 22);
            _placeholder.Click += delegate { _inputBox.Focus(); };
            _composerCard.Controls.Add(_placeholder);
            _placeholder.BringToFront();

            PillButton btnAttach = MakeMiniTool("文件", UiIcon.Paperclip);
            btnAttach.Location = new Point(10, 60); btnAttach.Size = new Size(62, 26);
            btnAttach.Click += delegate { PickContextFiles(); };
            _composerCard.Controls.Add(btnAttach);

            PillButton btnTpl = MakeMiniTool("模板", UiIcon.Template);
            btnTpl.Location = new Point(76, 60); btnTpl.Size = new Size(62, 26);
            btnTpl.Click += delegate
            {
                if (string.IsNullOrWhiteSpace(_inputBox.Text)) _inputBox.Text = TaskTemplate;
                else _inputBox.AppendText("\r\n\r\n" + TaskTemplate);
                _inputBox.Focus(); _inputBox.SelectionStart = _inputBox.Text.Length;
            };
            _composerCard.Controls.Add(btnTpl);

            _lblAttachInfo = new CleanLabel();
            _lblAttachInfo.Text = ""; _lblAttachInfo.Font = UiFonts.Tiny; _lblAttachInfo.ForeColor = Palette.Muted;
            _lblAttachInfo.Cursor = Cursors.Hand;
            _lblAttachInfo.Location = new Point(146, 60); _lblAttachInfo.Size = new Size(320, 26);
            _lblAttachInfo.Click += delegate { if (_attachedFiles.Count > 0) { _attachedFiles.Clear(); UpdateAttachLabel(); } };
            _composerCard.Controls.Add(_lblAttachInfo);

            _sendBtn = new PillButton();
            _sendBtn.Text = "发送"; _sendBtn.LeftIcon = UiIcon.Send; _sendBtn.IconSize = 13; _sendBtn.IconGap = 5;
            _sendBtn.Font = UiFonts.SmallBold; _sendBtn.Radius = 9;
            _sendBtn.FillColor = Palette.Primary; _sendBtn.HoverColor = Palette.PrimaryHover; _sendBtn.PressColor = Palette.PrimaryPress;
            _sendBtn.BorderColor = Color.Transparent; _sendBtn.TextColor = Color.White;
            _sendBtn.Size = new Size(72, 30);
            _sendBtn.Click += async delegate { await HandleSendOrStopAsync(); };
            _composerCard.Controls.Add(_sendBtn);

            _lblFootStatus = new CleanLabel();
            _lblFootStatus.Text = ""; _lblFootStatus.Font = UiFonts.Tiny; _lblFootStatus.ForeColor = Palette.Subtle;
            _lblFootStatus.HAlign = StringAlignment.Center;
            _composerHost.Controls.Add(_lblFootStatus);

            _chatFlow = new FlowLayoutPanel();
            _chatFlow.Dock = DockStyle.Fill;
            _chatFlow.FlowDirection = FlowDirection.TopDown;
            _chatFlow.WrapContents = false;
            _chatFlow.AutoScroll = true;
            _chatFlow.BackColor = Palette.CanvasBg;
            _chatFlow.Padding = new Padding(0, 14, 0, 14);
            _chatFlow.Resize += delegate { RelayoutMessages(); };
            _sheet.Controls.Add(_chatFlow);
            _chatFlow.BringToFront();

            _agentWorkspace = new AgentWorkspacePanel(_liveJobsDir);
            _agentWorkspace.SetUsageVisible(_prefs.ShowUsage);
            _agentWorkspace.Visible = false;
            _agentWorkspace.NodeSelected += delegate(string nodeId) { SelectWorkspaceNode(nodeId, true); };
            _agentWorkspace.BreadcrumbChanged += delegate(List<BreadcrumbSegment> segs) { _topBreadcrumb.SetSegments(segs); };
            _sheet.Controls.Add(_agentWorkspace);
            _agentWorkspace.BringToFront();

            DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) { foreach (string f in files) if (File.Exists(f) && !_attachedFiles.Contains(f)) _attachedFiles.Add(f); UpdateAttachLabel(); }
            };

            KeyDown += async delegate(object s, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await HandleSendOrStopAsync(); }
                else if (e.Control && e.KeyCode == Keys.N) { e.SuppressKeyPress = true; if (!_isGenerating) { if (_viewingJobsTab) SwitchSidebarTab(false); CreateNewSession(true); } }
                else if (e.Control && e.KeyCode == Keys.Oemcomma) { e.SuppressKeyPress = true; await OpenSettingsDialogAsync(); }
            };

            Shown += async delegate
            {
                LayoutWinBar();
                LayoutSidebarLists();
                LayoutTopBar();
                LayoutComposer();
                RefreshAgentJobs(true);
                bool launchedForJobs = string.Equals(_startupTab, "jobs", StringComparison.OrdinalIgnoreCase);
                if (launchedForJobs)
                {
                    SwitchSidebarTab(true);
                    if (!string.IsNullOrEmpty(_startupJobId)) SelectWorkspaceNode("job:" + _startupJobId, true);
                    bool prevTop = TopMost;
                    TopMost = true;
                    Activate();
                    Native.SetForegroundWindow(Handle);
                    TopMost = prevTop;
                }
                else
                {
                    _inputBox.Focus();
                }
                await EnsureBackendOnStartupAsync();
                _pollTimer.Start();
                if (!launchedForJobs
                    && !_prefs.OnboardingDone
                    && Environment.GetEnvironmentVariable("LOOMC_SKIP_ONBOARDING") != "1"
                    && Environment.GetEnvironmentVariable("LOOM_CONSOLE_SKIP_ONBOARDING") != "1"
                    && Environment.GetEnvironmentVariable("LOCAL_AI_CONSOLE_SKIP_ONBOARDING") != "1")
                {
                    _prefs.OnboardingDone = true;
                    ConsolePrefs.Save(_prefs);
                    OpenAgentConnectDialog(true);
                }
            };

            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (_isGenerating)
                {
                    DialogResult r = MessageBox.Show("正在生成回答，确定退出？", "退出", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) { e.Cancel = true; return; }
                    if (_cts != null) _cts.Cancel();
                }
                if (_pollTimer != null) { _pollTimer.Stop(); _pollTimer.Dispose(); }
                if (_jobsDebounceTimer != null) { _jobsDebounceTimer.Stop(); _jobsDebounceTimer.Dispose(); }
                if (_jobsActiveFallbackTimer != null) { _jobsActiveFallbackTimer.Stop(); _jobsActiveFallbackTimer.Dispose(); }
                if (_focusDebounceTimer != null) { _focusDebounceTimer.Stop(); _focusDebounceTimer.Dispose(); }
                if (_jobsWatcher != null) { _jobsWatcher.EnableRaisingEvents = false; _jobsWatcher.Dispose(); }
                if (_focusWatcher != null) { _focusWatcher.EnableRaisingEvents = false; _focusWatcher.Dispose(); }
                SaveCurrentSession();
                if (_prefs.StopOnClose && !string.IsNullOrEmpty(StopCmd)) StopBasaltSync();
                if (_http != null) { try { _http.Dispose(); } catch { } }
            };
        }

        private PillButton MakeCaptionBtn(UiIcon icon, Color hoverBg, Color pressBg, Color hoverIcon)
        {
            PillButton b = new PillButton();
            b.LeftIcon = icon; b.IconSize = 10; b.Radius = 7; b.PaddingX = 0;
            b.FillColor = Palette.ShellBg; b.HoverColor = hoverBg; b.PressColor = pressBg;
            b.BorderColor = Color.Transparent; b.IconColor = Palette.InkBody; b.HoverIconColor = hoverIcon;
            b.Size = new Size(34, 26);
            return b;
        }

        private void ToggleMaximize()
        {
            WindowState = (WindowState == FormWindowState.Maximized) ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        private void LayoutWinBar()
        {
            if (_winBar == null || _btnClose == null || _btnMax == null || _btnMin == null) return;
            int w = _winBar.ClientSize.Width;
            int y = (_winBar.ClientSize.Height - 26) / 2;
            int right = w - 10;
            _btnClose.Location = new Point(right - 34, y);
            _btnMax.Location = new Point(right - 72, y);
            _btnMin.Location = new Point(right - 110, y);
        }

        private PillButton MakeMiniTool(string text, UiIcon icon)
        {
            PillButton b = new PillButton();
            b.Text = text; b.LeftIcon = icon; b.IconSize = 12; b.IconGap = 4; b.PaddingX = 8;
            b.Font = UiFonts.Tiny; b.Radius = 8;
            b.FillColor = Color.Transparent; b.HoverColor = Palette.SurfaceHover; b.PressColor = Palette.SurfaceActive;
            b.BorderColor = Color.Transparent; b.TextColor = Palette.Muted; b.IconColor = Palette.Muted;
            return b;
        }

        private void LayoutSidebarLists()
        {
            if (_sidebar == null || _historyTree == null || _jobsTree == null || _sideFoot == null) return;
            int top = 190;
            int h = Math.Max(80, _sidebar.ClientSize.Height - top - _sideFoot.Height - 4);
            _historyTree.SetBounds(8, top, _sidebar.Width - 16, h);
            _jobsTree.SetBounds(8, top, _sidebar.Width - 16, h);
        }

        private void LayoutTopBar()
        {
            if (_topBar == null || _btnCtxPlugin == null || _btnBackendSwitch == null || _ddEffort == null || _topUsagePill == null || _lblSessionTitle == null || _topBreadcrumb == null) return;
            int rx = _topBar.ClientSize.Width - 18;
            int cy = Math.Max(2, (_topBar.ClientSize.Height - 28) / 2 - 2);

            if (_btnCtxPlugin.Visible) { _btnCtxPlugin.Location = new Point(rx - _btnCtxPlugin.Width, cy); rx = _btnCtxPlugin.Left - 8; }
            else if (_btnBackendSwitch.Visible) { _btnBackendSwitch.Location = new Point(rx - _btnBackendSwitch.Width, cy); rx = _btnBackendSwitch.Left - 8; }
            if (_ddEffort.Visible) { _ddEffort.Location = new Point(rx - _ddEffort.Width, cy); rx = _ddEffort.Left - 8; }
            if (_topUsagePill.Visible) { _topUsagePill.Location = new Point(rx - _topUsagePill.Width, cy + 2); rx = _topUsagePill.Left - 12; }

            _lblSessionTitle.Width = Math.Max(120, rx - _lblSessionTitle.Left - 8);
            _topBreadcrumb.Width = Math.Max(120, rx - _topBreadcrumb.Left - 8);
        }

        private void LayoutComposer()
        {
            if (_composerHost == null || _composerCard == null || _inputBox == null || _placeholder == null || _sendBtn == null || _lblFootStatus == null) return;
            int w = _composerHost.ClientSize.Width;
            int cardW = Math.Min(760, Math.Max(380, w - 56));
            int left = Math.Max(24, (w - cardW) / 2);
            _composerCard.Location = new Point(left, 2);
            _composerCard.Size = new Size(cardW, 94);
            _inputBox.Location = new Point(16, 12); _inputBox.Size = new Size(cardW - 32, 42);
            _placeholder.Location = new Point(16, 11); _placeholder.Width = Math.Max(120, cardW - 40);
            _sendBtn.Location = new Point(cardW - _sendBtn.Width - 10, 56);
            if (_lblAttachInfo != null) _lblAttachInfo.Width = Math.Max(60, _sendBtn.Left - _lblAttachInfo.Left - 10);
            _lblFootStatus.Location = new Point(left, 98); _lblFootStatus.Size = new Size(cardW, 15);
        }

        private void UpdateAttachLabel()
        {
            if (_attachedFiles.Count == 0) { _lblAttachInfo.Text = ""; return; }
            List<string> names = new List<string>();
            for (int i = 0; i < Math.Min(2, _attachedFiles.Count); i++) names.Add(Path.GetFileName(_attachedFiles[i]));
            _lblAttachInfo.Text = string.Join(", ", names.ToArray()) + (_attachedFiles.Count > 2 ? (" +" + (_attachedFiles.Count - 2)) : "");
        }

        private void PickContextFiles()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择参考文件"; dlg.Multiselect = true;
                dlg.Filter = "代码与文档|*.py;*.cs;*.ts;*.tsx;*.js;*.md;*.txt;*.json;*.ps1;*.cmd;*.sh|所有文件|*.*";
                if (dlg.ShowDialog() == DialogResult.OK) { foreach (string f in dlg.FileNames) if (!_attachedFiles.Contains(f)) _attachedFiles.Add(f); UpdateAttachLabel(); }
            }
        }

        private Tuple<string, string, List<UsageRow>> BuildGlobalUsageData()
        {
            TokenSavingsSummary s = TokenSavingsSummary.Compute(_jobSummaries);
            return Tuple.Create("累计节省", string.Format("{0:N0} tok", s.TotalTokens), s.ToPopoverRows());
        }

        private void UpdateTopUsagePill()
        {
            if (_topUsagePill == null) return;
            _topUsagePill.Visible = _prefs.ShowUsage;
            if (_prefs.ShowUsage) { TokenSavingsSummary s = TokenSavingsSummary.Compute(_jobSummaries); _topUsagePill.Text = "已省 " + TokenSavingsSummary.FormatK(s.TotalTokens) + " tok"; }
            LayoutTopBar();
        }

        private void ApplyPrefsToUi()
        {
            UpdateTopUsagePill();
            if (_agentWorkspace != null) _agentWorkspace.SetUsageVisible(_prefs.ShowUsage);
            if (_chatFlow != null) foreach (Control c in _chatFlow.Controls) { MessageView mv = c as MessageView; if (mv != null) mv.SetUsageVisible(_prefs.ShowUsage); }
        }

        private void ApplyBackendChrome()
        {
            if (_backend == null) return;
            string disp = string.IsNullOrEmpty(_backend.DisplayName) ? "LoomC" : _backend.DisplayName;
            if (_lblBrandTitle != null)
            {
                _lblBrandTitle.Text = "LoomC";
                int bw = Math.Max(52, UiText.MeasureSize("LoomC", UiFonts.SmallBold).Width + 4);
                _lblBrandTitle.Width = bw;
                if (_lblBrandSub != null) _lblBrandSub.Left = _lblBrandTitle.Right + 8;
            }
            if (_lblBrandSub != null) _lblBrandSub.Text = FormatBrandSubtitle();
            bool hasCtx = HasBasaltConfig;
            if (_btnCtxPlugin != null) { _btnCtxPlugin.Visible = hasCtx; _btnCtxPlugin.Text = ContextConfig.FormatCtxShort(_ctxCfg.MaxContext); }
            if (_btnBackendSwitch != null)
            {
                _btnBackendSwitch.Visible = !hasCtx;
                string shortLbl = (!string.IsNullOrEmpty(_backend.Engine) ? _backend.Engine : "后端");
                if (shortLbl.Length > 12) shortLbl = shortLbl.Substring(0, 12);
                _btnBackendSwitch.Text = shortLbl;
                _btnBackendSwitch.Width = Math.Max(78, UiText.MeasureSize(shortLbl, UiFonts.Small).Width + 46);
            }
            if (_ddEffort != null) _ddEffort.Visible = !_viewingJobsTab && _backend.SupportsReasoningEffort;
            if (_btnPower != null && string.IsNullOrEmpty(StartCmd))
            {
                _btnPower.Text = "切换后端";
                _btnPower.LeftIcon = UiIcon.Server;
                _btnPower.TextColor = Palette.InkBody;
                _btnPower.IconColor = Palette.Muted;
                _btnPower.HoverColor = Palette.ShellHover;
                _btnPower.Invalidate();
            }
            Text = hasCtx
                ? ("LoomC · " + ContextConfig.FormatCtxShort(_ctxCfg.MaxContext))
                : ("LoomC — " + disp);
            LayoutTopBar();
        }

        private async Task OpenBackendManagerAsync()
        {
            bool changed = false;
            using (BackendManagerDialog dlg = new BackendManagerDialog())
            {
                dlg.ShowDialog(this);
                changed = dlg.Changed;
            }
            if (changed)
            {
                _backend = BackendRegistry.LoadActive();
                _apiKey = BackendRegistry.ResolveApiKey(_backend);
                _liveModelName = "";
                ContextConfigStore.SetConfigPath(_backend.ConfigPath);
                _ctxCfg = ContextConfigStore.Load();
                ApplyBackendChrome();
                await PollStatusAsync();
            }
        }

        private async Task OpenSettingsDialogAsync()
        {
            string bSummary = (_backend != null ? _backend.DisplayName : "LoomC");
            if (_backend != null && !string.IsNullOrEmpty(_backend.ModelAlias) && _backend.ModelAlias != "auto")
                bSummary = _backend.DisplayName + " · " + _backend.ModelAlias;
            string webUrl = (_backend != null && _backend.Engine == "basalt") ? BaseUrl : "";
            bool hasStop = !string.IsNullOrEmpty(StopCmd);
            string action = null;
            using (SettingsDialog dlg = new SettingsDialog(_prefs, bSummary, webUrl, hasStop, ApplyPrefsToUi))
            {
                dlg.ShowDialog(this);
                action = dlg.RequestedAction;
            }
            if (action == "backends") await OpenBackendManagerAsync();
            else if (action == "connect") OpenAgentConnectDialog(false);
            else if (action == "webui" && !string.IsNullOrEmpty(webUrl)) { try { Process.Start(new ProcessStartInfo(webUrl) { UseShellExecute = true }); } catch { } }
        }

        private void OpenAgentConnectDialog(bool isFirstRun) { using (AgentConnectDialog dlg = new AgentConnectDialog(isFirstRun)) dlg.ShowDialog(this); }

        private string FormatBrandSubtitle()
        {
            if (_backend == null) return "";
            if (_backend.Engine == "basalt" && HasBasaltConfig)
                return string.Format("{0} · {1}", _ctxCfg.KvFormat, _ctxCfg.MaxRunning >= 2 ? "双槽" : "单槽");
            string m = !string.IsNullOrEmpty(_liveModelName) ? _liveModelName : _backend.ModelAlias;
            if (!string.IsNullOrEmpty(m) && m != "auto") return _backend.Engine + " · " + m;
            return _backend.Engine;
        }

        private void SwitchSidebarTab(bool showJobs)
        {
            _viewingJobsTab = showJobs;
            if (_tabs.SelectedIndex != (showJobs ? 1 : 0)) _tabs.SelectedIndex = showJobs ? 1 : 0;
            _historyTree.Visible = !showJobs;
            _jobsTree.Visible = showJobs;
            _chatFlow.Visible = !showJobs;
            _composerHost.Visible = !showJobs;
            _agentWorkspace.Visible = showJobs;
            _ddEffort.Visible = !showJobs && (_backend != null && _backend.SupportsReasoningEffort);
            _lblSessionTitle.Visible = !showJobs;
            _topBreadcrumb.Visible = showJobs;
            LayoutTopBar();

            if (showJobs) RefreshAgentJobs(true);
            else _lblSessionTitle.Text = _currentSession != null ? _currentSession.Title : "新对话";
        }

        private void RefreshAgentJobs(bool force)
        {
            try
            {
                bool changed;
                _jobSummaries = AgentJobStore.RefreshSummaries(_liveJobsDir, out changed);
                if (!force && !changed) return;

                int activeCnt = 0;
                foreach (JobSummary j in _jobSummaries) if (j.IsActive()) activeCnt++;
                if (_tabs != null) _tabs.RightBadgeCount = activeCnt;
                if (_jobsActiveFallbackTimer != null) _jobsActiveFallbackTimer.Enabled = (activeCnt > 0);
                UpdateTopUsagePill();

                _projectGroups = JobHierarchyBuilder.BuildProjects(_jobSummaries);
                _nodeLookup.Clear(); _jobParentConv.Clear();

                foreach (ProjectGroupNode p in _projectGroups)
                {
                    _nodeLookup[p.Id] = p;
                    if (!_hasAutoExpanded) _expandedNodes.Add(p.Id);
                    foreach (ConversationGroupNode c in p.Conversations)
                    {
                        _nodeLookup[c.Id] = c;
                        foreach (JobSummary j in c.Jobs) { string jid = "job:" + j.JobId; _nodeLookup[jid] = j; _jobParentConv[jid] = c; }
                    }
                }
                if (_projectGroups.Count > 0) _hasAutoExpanded = true;
                if (string.IsNullOrEmpty(_selectedNodeId) || !_nodeLookup.ContainsKey(_selectedNodeId))
                    _selectedNodeId = _projectGroups.Count > 0 ? _projectGroups[0].Id : null;

                RebuildJobsTree();
                if (_viewingJobsTab) { if (_selectedNodeId != null) RenderWorkspaceNode(_selectedNodeId); else _agentWorkspace.ShowEmpty(); }
            }
            catch { }
        }

        private void RebuildJobsTree()
        {
            List<TreeItem> items = new List<TreeItem>();
            foreach (ProjectGroupNode p in _projectGroups)
            {
                bool pExp = _expandedNodes.Contains(p.Id);
                string subDt = string.IsNullOrEmpty(p.ShortDateTime)
                    ? (p.TotalJobs + " 单")
                    : (p.ShortDateTime + " · " + p.TotalJobs + " 单");
                items.Add(new TreeItem
                {
                    Id = p.Id, Level = 0, CustomHeight = 44,
                    Label = p.ProjectName, SubLabel = subDt,
                    RightBadge = p.CallerDisplay, PillBadge = true,
                    Icon = UiIcon.Folder, IconColor = p.ActiveJobs > 0 ? Palette.AmberDot : Palette.Muted,
                    HasChildren = p.Conversations.Count > 0, Expanded = pExp, BoldText = true, Tag = p
                });
                if (!pExp) continue;
                foreach (ConversationGroupNode c in p.Conversations)
                {
                    bool cExp = _expandedNodes.Contains(c.Id);
                    items.Add(new TreeItem
                    {
                        Id = c.Id, Level = 1, CustomHeight = 28,
                        Label = c.Title, RightBadge = c.Jobs.Count.ToString(), PillBadge = false,
                        Icon = UiIcon.Message, IconColor = c.ActiveJobs > 0 ? Palette.AmberDot : Palette.Muted,
                        HasChildren = c.Jobs.Count > 0, Expanded = cExp, Tag = c
                    });
                    if (!cExp) continue;
                    foreach (JobSummary j in c.Jobs)
                    {
                        Color dot = j.IsActive() ? Palette.AmberDot : ((j.VerifyResult == "pass" || j.State == "done") ? Palette.GreenDot : (j.VerifyResult == "retry" ? Palette.AmberDot : Palette.RedDot));
                        items.Add(new TreeItem { Id = "job:" + j.JobId, Level = 2, CustomHeight = 26, Label = j.Title, DotColor = dot, HasChildren = false, Tag = j });
                    }
                }
            }
            _jobsTree.SetItems(items);
            _jobsTree.SelectedId = _selectedNodeId;
        }

        private void SelectWorkspaceNode(string nodeId, bool expandAncestors)
        {
            if (string.IsNullOrEmpty(nodeId) || !_nodeLookup.ContainsKey(nodeId)) return;
            _selectedNodeId = nodeId;
            if (expandAncestors)
            {
                object obj = _nodeLookup[nodeId];
                ConversationGroupNode c = obj as ConversationGroupNode;
                if (c != null && c.Project != null) _expandedNodes.Add(c.Project.Id);
                JobSummary j = obj as JobSummary;
                if (j != null) { ConversationGroupNode pc; if (_jobParentConv.TryGetValue(nodeId, out pc)) { _expandedNodes.Add(pc.Id); if (pc.Project != null) _expandedNodes.Add(pc.Project.Id); } }
                RebuildJobsTree();
            }
            else _jobsTree.SelectedId = nodeId;
            RenderWorkspaceNode(nodeId);
        }

        private void RenderWorkspaceNode(string nodeId)
        {
            object obj;
            if (!_nodeLookup.TryGetValue(nodeId, out obj)) { _agentWorkspace.ShowEmpty(); return; }
            ProjectGroupNode p = obj as ProjectGroupNode;
            if (p != null) { _agentWorkspace.ShowProject(p); return; }
            ConversationGroupNode c = obj as ConversationGroupNode;
            if (c != null) { _agentWorkspace.ShowConversation(c); return; }
            JobSummary j = obj as JobSummary;
            if (j != null) { ConversationGroupNode pc; _jobParentConv.TryGetValue(nodeId, out pc); _agentWorkspace.ShowJob(pc, j); }
        }

        private async Task OpenContextPluginAsync()
        {
            _ctxCfg = ContextConfigStore.Load();
            using (ContextPluginDialog dlg = new ContextPluginDialog(_ctxCfg))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.ResultConfig == null) return;
                _ctxCfg = dlg.ResultConfig; ContextConfigStore.Save(_ctxCfg);
                string ctxS = ContextConfig.FormatCtxShort(_ctxCfg.MaxContext);
                _btnCtxPlugin.Text = ctxS; _btnCtxPlugin.Invalidate();
                _lblBrandSub.Text = FormatBrandSubtitle();
                Text = _backend.DisplayName + " · " + ctxS;
                if (!dlg.ShouldRestart) { _lblFootStatus.Text = "已保存 " + ctxS + "，下次启动生效"; return; }
                if (_isGenerating) { _pendingRestartForCtx = true; _lblFootStatus.Text = "已保存 " + ctxS + "，生成结束后重启"; return; }
                await RestartBasaltForConfigAsync(ctxS);
            }
        }

        private async Task RestartBasaltForConfigAsync(string ctxLabel)
        {
            _lblFootStatus.Text = "正在重启加载 " + ctxLabel + "…";
            SetStatusIndicator("重启中", Palette.AmberDot);
            _booting = true; _serverLoaded = false;
            await Task.Run(delegate { StopBasaltSync(); Thread.Sleep(1500); });
            StartBasaltBackground();
        }

        private void SetStatusIndicator(string text, Color dotColor)
        {
            if (_lblStatus == null) return;
            _lblStatus.Text = text; _lblStatus.IconColor = dotColor; _lblStatus.Invalidate();
        }

        private string SelectedEffort()
        {
            switch (_ddEffort.SelectedIndex) { case 1: return "none"; case 2: return "high"; case 3: return "xhigh"; default: return "low"; }
        }

        private void RefreshSendButtonLabel()
        {
            if (_isGenerating)
            {
                _sendBtn.Text = "停止"; _sendBtn.LeftIcon = UiIcon.Stop;
                _sendBtn.FillColor = Palette.RedDot; _sendBtn.HoverColor = Palette.RedText; _sendBtn.PressColor = Palette.RedText;
            }
            else
            {
                _sendBtn.Text = (_pendingPlanText != null && _inputBox.TextLength == 0) ? "批准" : "发送";
                _sendBtn.LeftIcon = UiIcon.Send;
                _sendBtn.FillColor = Palette.Primary; _sendBtn.HoverColor = Palette.PrimaryHover; _sendBtn.PressColor = Palette.PrimaryPress;
            }
            _sendBtn.Width = 72;
            if (_composerCard != null) _sendBtn.Location = new Point(_composerCard.Width - _sendBtn.Width - 10, 56);
            _sendBtn.Invalidate();
        }

        private void LoadSessions()
        {
            _sessions.Clear();
            try
            {
                string[] files = Directory.GetFiles(AppPaths.HistoryDir, "session_*.json");
                Array.Sort(files, delegate(string a, string b) { return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)); });
                for (int i = 0; i < Math.Min(25, files.Length); i++)
                {
                    try
                    {
                        SessionRecord rec = _json.Deserialize<SessionRecord>(File.ReadAllText(files[i], Encoding.UTF8));
                        if (rec != null && !string.IsNullOrEmpty(rec.Id) && !_sessions.Exists(delegate(SessionRecord s) { return s.Id == rec.Id; }))
                            _sessions.Add(rec);
                    }
                    catch { }
                }
            }
            catch { }
            RebuildHistorySidebar();
        }

        // 只有欢迎语、还没有用户发言的会话属于“新对话”占位，不计入历史、也不应重复出现。
        private static bool IsBlankSession(SessionRecord rec)
        {
            if (rec == null || rec.Messages == null) return true;
            foreach (ChatMessage m in rec.Messages) if (m != null && m.Role == "user") return false;
            return true;
        }

        private string NewSessionId()
        {
            string baseId = "session_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            string id = baseId; int n = 1;
            while (File.Exists(Path.Combine(AppPaths.HistoryDir, id + ".json")) || _sessions.Exists(delegate(SessionRecord s) { return s != null && s.Id == id; }))
                id = baseId + "_" + (++n);
            return id;
        }

        private void SaveCurrentSession()
        {
            if (_currentSession == null || _currentSession.Messages == null || _currentSession.Messages.Count <= 1 || IsBlankSession(_currentSession)) return;
            try
            {
                _currentSession.UpdatedAt = DateTime.Now.ToString("MM-dd HH:mm");
                AppPaths.AtomicWriteText(Path.Combine(AppPaths.HistoryDir, _currentSession.Id + ".json"), _json.Serialize(_currentSession));
            }
            catch { }
        }

        private void CreateNewSession(bool focusInput)
        {
            SaveCurrentSession();
            // 清掉之前遗留的空白占位（不是当前会话），列表里最多只保留一个“新对话”。
            for (int i = _sessions.Count - 1; i >= 0; i--)
                if (!object.ReferenceEquals(_sessions[i], _currentSession) && IsBlankSession(_sessions[i])) _sessions.RemoveAt(i);
            // 当前已经在空白新对话里：直接复用它，不再插入一条新的“新对话”。
            if (_currentSession != null && IsBlankSession(_currentSession))
            {
                SelectSession(_currentSession);
                if (focusInput) _inputBox.Focus();
                return;
            }
            string mName = (_backend != null && !string.IsNullOrEmpty(_backend.DisplayName)) ? _backend.DisplayName : "LoomC";
            SessionRecord rec = new SessionRecord { Id = NewSessionId(), Title = "新对话", UpdatedAt = DateTime.Now.ToString("MM-dd HH:mm") };
            rec.Messages.Add(new ChatMessage { Role = "assistant", TimeStr = DateTime.Now.ToString("HH:mm"), Content = "已准备就绪，可直接对话或派发结构化工单。", Meta = "", ModelName = mName });
            _sessions.Insert(0, rec);
            SelectSession(rec);
            if (focusInput) _inputBox.Focus();
        }

        private void SelectSession(SessionRecord rec)
        {
            // 离开空白占位时不保留它，避免历史栏残留一条“新对话”。
            if (_currentSession != null && !object.ReferenceEquals(_currentSession, rec) && IsBlankSession(_currentSession))
                _sessions.Remove(_currentSession);
            _currentSession = rec; _pendingPlanText = null; _pendingPlanTask = null;
            if (!_viewingJobsTab) _lblSessionTitle.Text = rec.Title;
            RenderAllMessages(); RebuildHistorySidebar(); RefreshSendButtonLabel();
        }

        private void RebuildHistorySidebar()
        {
            List<TreeItem> items = new List<TreeItem>();
            foreach (SessionRecord rec in _sessions)
                items.Add(new TreeItem { Id = rec.Id, Level = 0, Label = rec.Title, BoldText = (_currentSession != null && rec.Id == _currentSession.Id), Tag = rec });
            _historyTree.SetItems(items);
            if (_currentSession != null) _historyTree.SelectedId = _currentSession.Id;
        }

        private void RenderAllMessages()
        {
            _chatFlow.SuspendLayout(); _chatFlow.Controls.Clear();
            int w = Math.Max(400, _chatFlow.ClientSize.Width - 20);
            foreach (ChatMessage m in _currentSession.Messages) { MessageView mv = new MessageView(m, _prefs.ShowUsage, RelayoutMessages); _chatFlow.Controls.Add(mv); mv.LayoutForWidth(w); }
            _chatFlow.ResumeLayout(); ScrollChatToBottom();
        }

        private void RelayoutMessages()
        {
            if (_chatFlow == null) return;
            int w = Math.Max(400, _chatFlow.ClientSize.Width - 20);
            _chatFlow.SuspendLayout();
            foreach (Control c in _chatFlow.Controls) { MessageView mv = c as MessageView; if (mv != null) mv.LayoutForWidth(w); }
            _chatFlow.ResumeLayout();
        }

        private void ScrollChatToBottom()
        {
            try { if (_chatFlow.Controls.Count > 0) _chatFlow.ScrollControlIntoView(_chatFlow.Controls[_chatFlow.Controls.Count - 1]); } catch { }
        }

        private async Task EnsureBackendOnStartupAsync()
        {
            await PollStatusAsync();
            if (!_serverLoaded && !_booting && !string.IsNullOrEmpty(StartCmd)) StartBasaltBackground();
        }

        private void StartBasaltBackground()
        {
            if (string.IsNullOrEmpty(StartCmd)) return;
            _booting = true; SetStatusIndicator("启动中", Palette.AmberDot);
            if (_pollTimer != null) _pollTimer.Interval = 2500;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + StartCmd + "\"");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception ex) { _booting = false; _lblFootStatus.Text = "启动失败：" + ex.Message; }
        }

        private void StopBasaltSync()
        {
            if (string.IsNullOrEmpty(StopCmd)) return;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + StopCmd + "\"");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process p = Process.Start(psi); if (p != null) p.WaitForExit(8000);
            }
            catch { }
        }

        private async Task TogglePowerAsync()
        {
            if (string.IsNullOrEmpty(StartCmd))
            {
                await OpenBackendManagerAsync();
                return;
            }
            if (_isGenerating)
            {
                if (MessageBox.Show("正在生成，停止服务会中断回答。继续？", "停止服务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                if (_cts != null) _cts.Cancel();
            }
            if (_serverLoaded || _booting)
            {
                _btnPower.Enabled = false; _lblFootStatus.Text = "正在停止服务…";
                await Task.Run(delegate { StopBasaltSync(); });
                _booting = false; _serverLoaded = false; _btnPower.Enabled = true;
                await PollStatusAsync(); _lblFootStatus.Text = "服务已停止";
            }
            else StartBasaltBackground();
        }

        private void UpdatePowerButton(bool running)
        {
            if (string.IsNullOrEmpty(StartCmd))
            {
                _btnPower.Text = "切换后端"; _btnPower.LeftIcon = UiIcon.Server;
                _btnPower.TextColor = Palette.InkBody; _btnPower.IconColor = Palette.Muted; _btnPower.HoverColor = Palette.ShellHover;
                _btnPower.Invalidate();
                return;
            }
            _btnPower.LeftIcon = UiIcon.Power;
            if (running) { _btnPower.Text = "停止服务"; _btnPower.TextColor = Palette.RedText; _btnPower.IconColor = Palette.RedDot; _btnPower.HoverColor = Palette.RedFill; }
            else { _btnPower.Text = "启动服务"; _btnPower.TextColor = Palette.Ink; _btnPower.IconColor = Palette.Ink; _btnPower.HoverColor = Palette.ShellHover; }
            _btnPower.Invalidate();
        }

        private void UpdateUniversalRamTelemetry()
        {
            try
            {
                Native.MEMORYSTATUSEX mem = new Native.MEMORYSTATUSEX();
                if (Native.GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
                {
                    double totGib = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                    double usedGib = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                    _lblRamVal.Text = string.Format("{0:0.0} / {1:0.0} GB", usedGib, totGib);
                    _barRam.Ratio = usedGib / totGib;
                }
            }
            catch { }
        }

        private async Task UpdateUniversalVramTelemetryAsync()
        {
            if (_nvidiaUnavailable) return;
            if ((DateTime.UtcNow - _lastNvidiaCheckUtc).TotalSeconds < 5.0) return;
            _lastNvidiaCheckUtc = DateTime.UtcNow;
            string line = await Task.Run(delegate
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=memory.used,memory.total --format=csv,noheader,nounits");
                    psi.RedirectStandardOutput = true; psi.UseShellExecute = false; psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        string o = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(1500);
                        return o;
                    }
                }
                catch { return "__NA__"; }
            });
            if (IsDisposed) return;
            if (line == "__NA__") { _nvidiaUnavailable = true; return; }
            try
            {
                string first = (line ?? "").Split('\n')[0].Trim();
                string[] parts = first.Split(',');
                if (parts.Length >= 2)
                {
                    double usedMib = double.Parse(parts[0].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                    double totMib = double.Parse(parts[1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                    if (totMib > 0)
                    {
                        double ratio = usedMib / totMib;
                        _lblVramVal.Text = string.Format("{0:0.0} / {1:0.0} GB", usedMib / 1024.0, totMib / 1024.0);
                        _barVram.BarColor = ratio >= 0.95 ? Palette.RedDot : (ratio >= 0.90 ? Palette.AmberDot : Palette.Primary);
                        _barVram.Ratio = ratio;
                    }
                }
            }
            catch { }
        }

        private async Task PollStatusAsync()
        {
            if (_polling) return; _polling = true;
            try
            {
                bool isBasalt = (_backend != null && _backend.Engine == "basalt");
                string cleanBase = BaseUrl.TrimEnd('/');
                if (cleanBase.EndsWith("/v1")) cleanBase = cleanBase.Substring(0, cleanBase.Length - 3).TrimEnd('/');
                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, cleanBase + (isBasalt ? "/v1/status" : "/v1/models"));
                if (!string.IsNullOrEmpty(_apiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
                using (CancellationTokenSource cts = new CancellationTokenSource(1800))
                using (HttpResponseMessage resp = await _http.SendAsync(req, cts.Token))
                {
                    if (resp.IsSuccessStatusCode)
                    {
                        string body = await resp.Content.ReadAsStringAsync();
                        if (isBasalt) ApplyStatusDict(_json.Deserialize<Dictionary<string, object>>(body));
                        else
                        {
                            _serverLoaded = true; _booting = false;
                            try
                            {
                                Dictionary<string, object> md = _json.Deserialize<Dictionary<string, object>>(body);
                                IList arr = (md != null && md.ContainsKey("data")) ? md["data"] as IList : null;
                                if (arr != null && arr.Count > 0 && arr[0] is Dictionary<string, object>)
                                {
                                    Dictionary<string, object> m0 = (Dictionary<string, object>)arr[0];
                                    if (m0.ContainsKey("id") && m0["id"] != null) _liveModelName = m0["id"].ToString();
                                }
                            }
                            catch { }
                            if (_lblBrandSub != null) _lblBrandSub.Text = FormatBrandSubtitle();
                            SetStatusIndicator("就绪", Palette.GreenDot);
                            UpdatePowerButton(true);
                            UpdateUniversalRamTelemetry();
                            await UpdateUniversalVramTelemetryAsync();
                        }
                        if (_pollTimer != null) _pollTimer.Interval = 2500;
                        return;
                    }
                }
            }
            catch { }
            finally { _polling = false; }

            _serverLoaded = false;
            UpdateUniversalRamTelemetry();
            if (_booting) { SetStatusIndicator("加载中", Palette.AmberDot); UpdatePowerButton(true); if (_pollTimer != null) _pollTimer.Interval = 2500; }
            else { SetStatusIndicator("未连接", Palette.Subtle); UpdatePowerButton(false); if (_pollTimer != null) _pollTimer.Interval = 5000; }
        }

        private double GetNum(Dictionary<string, object> d, string k, double defVal)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return defVal;
            try { return Convert.ToDouble(d[k]); } catch { return defVal; }
        }

        private void ApplyStatusDict(Dictionary<string, object> d)
        {
            bool loaded = d.ContainsKey("loaded") && d["loaded"] is bool && (bool)d["loaded"];
            bool loading = d.ContainsKey("loading") && d["loading"] is bool && (bool)d["loading"];
            _serverLoaded = loaded; if (loaded) _booting = false;
            if (loaded) SetStatusIndicator("就绪", Palette.GreenDot);
            else if (loading || _booting) SetStatusIndicator("加载中", Palette.AmberDot);
            else SetStatusIndicator("已卸载", Palette.Subtle);
            UpdatePowerButton(true);

            if (loaded && d.ContainsKey("cache_max_tokens"))
            {
                int liveCtx = (int)GetNum(d, "cache_max_tokens", _ctxCfg.MaxContext);
                if (liveCtx > 0) { string liveS = ContextConfig.FormatCtxShort(liveCtx); if (_btnCtxPlugin != null && _btnCtxPlugin.Text != liveS) { _btnCtxPlugin.Text = liveS; _btnCtxPlugin.Invalidate(); Text = _backend.DisplayName + " · " + liveS; } }
            }
            Dictionary<string, object> machine = d.ContainsKey("machine") ? d["machine"] as Dictionary<string, object> : null;
            if (machine != null)
            {
                Dictionary<string, object> gpu = machine.ContainsKey("gpu") ? machine["gpu"] as Dictionary<string, object> : null;
                if (gpu != null)
                {
                    double usedMib = GetNum(gpu, "used_mib", 0), totMib = GetNum(gpu, "total_mib", 16303);
                    double ratio = totMib > 0 ? usedMib / totMib : 0;
                    _lblVramVal.Text = string.Format("{0:0.0} / {1:0.0} GB", usedMib / 1024.0, totMib / 1024.0);
                    _barVram.BarColor = ratio >= 0.95 ? Palette.RedDot : (ratio >= 0.90 ? Palette.AmberDot : Palette.Primary);
                    _barVram.Ratio = ratio;
                }
                Dictionary<string, object> ram = machine.ContainsKey("ram") ? machine["ram"] as Dictionary<string, object> : null;
                if (ram != null)
                {
                    double ru = GetNum(ram, "used_gib", 0), rt = GetNum(ram, "total_gib", 63.5);
                    _lblRamVal.Text = string.Format("{0:0.0} / {1:0.0} GB", ru, rt);
                    _barRam.Ratio = rt > 0 ? ru / rt : 0;
                }
            }
            Dictionary<string, object> lt = d.ContainsKey("last_timings") ? d["last_timings"] as Dictionary<string, object> : null;
            if (lt != null) { double tps = GetNum(lt, "predicted_per_second", 0); if (tps > 0) _lblSpeed.Text = string.Format("{0:0} tok/s", tps); }
        }

        private async Task HandleSendOrStopAsync()
        {
            if (_isGenerating) { if (_cts != null) _cts.Cancel(); return; }
            if (!_serverLoaded) { if (!_booting && !string.IsNullOrEmpty(StartCmd)) StartBasaltBackground(); _lblFootStatus.Text = string.IsNullOrEmpty(StartCmd) ? "未连接到本地 AI，请点击「切换后端」" : "服务启动中，请稍候…"; return; }

            bool approvePlan = (_pendingPlanText != null && string.IsNullOrWhiteSpace(_inputBox.Text));
            string userText = approvePlan ? "批准计划，开始执行" : _inputBox.Text.Trim();
            if (string.IsNullOrEmpty(userText)) return;

            bool isPlanStage = (!approvePlan && _prefs.WorkerMode && _prefs.PlanFirst);
            string actualPrompt = userText;
            if (approvePlan)
            {
                actualPrompt = "The orchestrator approved this plan:\n<<<PLAN\n" + _pendingPlanText + "\nPLAN>>>\n\nNow execute the original task below and deliver the final result:\n\n" + _pendingPlanTask;
                _pendingPlanText = null; _pendingPlanTask = null;
            }

            _inputBox.Clear();
            if (_currentSession.Title == "新对话")
            {
                string t = userText.Replace("\r", " ").Replace("\n", " ").Trim();
                _currentSession.Title = t.Length > 16 ? t.Substring(0, 16) + "…" : t;
                _lblSessionTitle.Text = _currentSession.Title; RebuildHistorySidebar();
            }

            ChatMessage uMsg = new ChatMessage { Role = "user", Content = userText, TimeStr = DateTime.Now.ToString("HH:mm") };
            _currentSession.Messages.Add(uMsg); AddMessageView(uMsg);
            ChatMessage aMsg = new ChatMessage { Role = "assistant", Content = "", Reasoning = "", TimeStr = DateTime.Now.ToString("HH:mm"), Meta = "连接中…", ModelName = ModelAlias };
            _currentSession.Messages.Add(aMsg); MessageView aView = AddMessageView(aMsg);

            _isGenerating = true; _cts = new CancellationTokenSource(); RefreshSendButtonLabel();
            Stopwatch sw = Stopwatch.StartNew(); double? ttftSec = null; double finalTps = 0; int promptTok = 0, compTok = 0, cachedTok = 0;

            try
            {
                List<Dictionary<string, object>> messages = new List<Dictionary<string, object>>();
                StringBuilder sysSb = new StringBuilder();
                if (_prefs.WorkerMode) { sysSb.Append(WorkerSystemPrompt); if (isPlanStage) sysSb.Append(PlanSuffix); }
                if (_attachedFiles.Count > 0)
                {
                    sysSb.Append("\n\nREFERENCE CONTEXT (read-only):\n");
                    foreach (string f in _attachedFiles) { try { sysSb.Append("\n--- FILE: ").Append(Path.GetFileName(f)).Append(" ---\n").Append(File.ReadAllText(f, Encoding.UTF8)).Append("\n--- END FILE ---\n"); } catch { } }
                }
                if (sysSb.Length > 0) { Dictionary<string, object> sm = new Dictionary<string, object>(); sm["role"] = "system"; sm["content"] = sysSb.ToString(); messages.Add(sm); }
                int startIdx = (_currentSession.Messages.Count > 0 && _currentSession.Messages[0].Role == "assistant") ? 1 : 0;
                for (int i = startIdx; i < _currentSession.Messages.Count - 1; i++)
                {
                    ChatMessage hm = _currentSession.Messages[i];
                    Dictionary<string, object> dm = new Dictionary<string, object>(); dm["role"] = hm.Role; dm["content"] = (i == _currentSession.Messages.Count - 2) ? actualPrompt : hm.Content; messages.Add(dm);
                }
                string activeModel = (ModelAlias == "auto" && !string.IsNullOrEmpty(_liveModelName)) ? _liveModelName : ModelAlias;
                aMsg.ModelName = activeModel;
                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["model"] = activeModel; payload["messages"] = messages; payload["temperature"] = _prefs.WorkerMode ? 0.3 : 0.7;
                payload["max_tokens"] = 8192; payload["stream"] = true;
                if (_backend != null && _backend.SupportsReasoningEffort) payload["reasoning_effort"] = SelectedEffort();
                Dictionary<string, object> sopt = new Dictionary<string, object>(); sopt["include_usage"] = true; payload["stream_options"] = sopt;

                string cleanBase = BaseUrl.TrimEnd('/');
                if (cleanBase.EndsWith("/v1")) cleanBase = cleanBase.Substring(0, cleanBase.Length - 3).TrimEnd('/');
                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, cleanBase + "/v1/chat/completions");
                req.Content = new StringContent(_json.Serialize(payload), Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(_apiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
                req.Headers.Add("x-session-id", _currentSession.Id);

                StringBuilder contentSb = new StringBuilder(); StringBuilder reasonSb = new StringBuilder(); long lastUiMs = 0;
                using (HttpResponseMessage resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, _cts.Token))
                {
                    if (!resp.IsSuccessStatusCode) throw new Exception("HTTP " + (int)resp.StatusCode + ": " + await resp.Content.ReadAsStringAsync());
                    using (Stream stream = await resp.Content.ReadAsStreamAsync())
                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string line;
                        while ((line = await reader.ReadLineAsync()) != null)
                        {
                            if (_cts.IsCancellationRequested) break;
                            if (!line.StartsWith("data:")) continue;
                            string data = line.Substring(5).Trim();
                            if (data == "[DONE]" || data.Length == 0) continue;
                            Dictionary<string, object> chunk = null;
                            try { chunk = _json.Deserialize<Dictionary<string, object>>(data); } catch { continue; }
                            if (chunk == null) continue;
                            if (chunk.ContainsKey("usage") && chunk["usage"] is Dictionary<string, object>)
                            {
                                Dictionary<string, object> u = (Dictionary<string, object>)chunk["usage"];
                                promptTok = (int)GetNum(u, "prompt_tokens", promptTok); compTok = (int)GetNum(u, "completion_tokens", compTok);
                                Dictionary<string, object> pd = u.ContainsKey("prompt_tokens_details") ? u["prompt_tokens_details"] as Dictionary<string, object> : null;
                                if (pd != null) cachedTok = (int)GetNum(pd, "cached_tokens", cachedTok);
                            }
                            if (chunk.ContainsKey("timings") && chunk["timings"] is Dictionary<string, object>)
                            {
                                Dictionary<string, object> tm = (Dictionary<string, object>)chunk["timings"];
                                finalTps = GetNum(tm, "predicted_per_second", finalTps);
                                if (cachedTok == 0) cachedTok = (int)GetNum(tm, "cache_n", 0);
                            }
                            IList choices = chunk.ContainsKey("choices") ? chunk["choices"] as IList : null;
                            if (choices != null && choices.Count > 0)
                            {
                                Dictionary<string, object> c0 = choices[0] as Dictionary<string, object>;
                                Dictionary<string, object> delta = (c0 != null && c0.ContainsKey("delta")) ? c0["delta"] as Dictionary<string, object> : null;
                                if (delta != null)
                                {
                                    string rPart = delta.ContainsKey("reasoning_content") ? delta["reasoning_content"] as string : null;
                                    if (rPart == null && delta.ContainsKey("reasoning")) rPart = delta["reasoning"] as string;
                                    string cPart = delta.ContainsKey("content") ? delta["content"] as string : null;
                                    if (!string.IsNullOrEmpty(rPart)) { if (!ttftSec.HasValue) ttftSec = sw.Elapsed.TotalSeconds; reasonSb.Append(rPart); }
                                    if (!string.IsNullOrEmpty(cPart)) { if (!ttftSec.HasValue) ttftSec = sw.Elapsed.TotalSeconds; contentSb.Append(cPart); }
                                }
                            }
                            long nowMs = sw.ElapsedMilliseconds;
                            if (nowMs - lastUiMs >= 45)
                            {
                                lastUiMs = nowMs; aMsg.Reasoning = reasonSb.ToString(); aMsg.Content = contentSb.ToString();
                                aMsg.Meta = string.Format("输出中 {0:0.0}s", Math.Max(0.1, sw.Elapsed.TotalSeconds));
                                aView.UpdateContent(true); aView.LayoutForWidth(Math.Max(400, _chatFlow.ClientSize.Width - 20)); ScrollChatToBottom();
                            }
                        }
                    }
                }

                aMsg.Reasoning = reasonSb.ToString(); aMsg.Content = contentSb.ToString();
                double totalSec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                if (finalTps <= 0 && compTok > 0) finalTps = compTok / Math.Max(0.05, totalSec - (ttftSec ?? 0));
                aMsg.PromptTokens = promptTok; aMsg.CompletionTokens = compTok; aMsg.CachedTokens = cachedTok; aMsg.DecodeTps = finalTps; aMsg.TotalSec = totalSec;
                Match smMatch = StatusRe.Match(aMsg.Content);
                if (smMatch.Success) aMsg.StatusBadge = smMatch.Groups[1].Value.ToUpperInvariant();
                if (isPlanStage) { _pendingPlanText = aMsg.Content; _pendingPlanTask = userText; }
                aMsg.Meta = finalTps > 0 ? string.Format("{0:0.0} tok/s", finalTps) : "";
                aView.UpdateContent(false); aView.LayoutForWidth(Math.Max(400, _chatFlow.ClientSize.Width - 20)); ScrollChatToBottom();
                _lblFootStatus.Text = isPlanStage ? "计划已生成，点击「批准」执行" : "";
                SaveCurrentSession();
            }
            catch (OperationCanceledException)
            {
                aMsg.Meta = "已中止"; aView.UpdateContent(false); aView.LayoutForWidth(Math.Max(400, _chatFlow.ClientSize.Width - 20)); _lblFootStatus.Text = "已中止";
            }
            catch (Exception ex)
            {
                aMsg.Content = "请求失败：" + ex.Message; aMsg.StatusBadge = "BLOCKED"; aMsg.Meta = "";
                aView.UpdateContent(false); aView.LayoutForWidth(Math.Max(400, _chatFlow.ClientSize.Width - 20)); _lblFootStatus.Text = "错误：" + ex.Message;
            }
            finally { _isGenerating = false; if (_cts != null) { _cts.Dispose(); _cts = null; } RefreshSendButtonLabel(); }
            if (_pendingRestartForCtx) { _pendingRestartForCtx = false; await RestartBasaltForConfigAsync(ContextConfig.FormatCtxShort(_ctxCfg.MaxContext)); }
            await PollStatusAsync();
        }

        private MessageView AddMessageView(ChatMessage m)
        {
            int w = Math.Max(400, _chatFlow.ClientSize.Width - 20);
            MessageView mv = new MessageView(m, _prefs.ShowUsage, RelayoutMessages);
            _chatFlow.Controls.Add(mv); mv.LayoutForWidth(w); ScrollChatToBottom();
            return mv;
        }
    }

    static class Program
    {
        private static Mutex _singleMutex;

        [STAThread]
        static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try { Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllText(Path.Combine(AppPaths.DataDir, "crash.log"), e.ExceptionObject.ToString()); } catch { }
            };
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                try { Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllText(Path.Combine(AppPaths.DataDir, "crash.log"), e.Exception.ToString()); } catch { }
            };

            string tab = "";
            string jobId = "";
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? "";
                    if (a.StartsWith("--tab=", StringComparison.OrdinalIgnoreCase)) tab = a.Substring(6).Trim();
                    else if (a.StartsWith("--job=", StringComparison.OrdinalIgnoreCase)) jobId = a.Substring(6).Trim();
                }
            }

            bool createdNew = true;
            try { _singleMutex = new Mutex(true, @"Local\LoomC_SingleInstance", out createdNew); }
            catch { createdNew = true; }

            if (!createdNew)
            {
                try
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> sig = new Dictionary<string, object>();
                    sig["tab"] = string.IsNullOrEmpty(tab) ? "jobs" : tab;
                    sig["job_id"] = jobId;
                    sig["ts"] = DateTime.UtcNow.Ticks;
                    AppPaths.AtomicWriteText(AppPaths.FocusSignalPath, js.Serialize(sig));
                }
                catch { }
                return;
            }

            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { Application.Run(new MainForm(tab, jobId)); }
            finally { if (_singleMutex != null) { try { _singleMutex.ReleaseMutex(); } catch { } _singleMutex.Dispose(); } }
        }
    }
}
