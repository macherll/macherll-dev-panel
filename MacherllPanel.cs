using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MacherllPanel
{
    public class ServiceItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private void OnChanged(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        private bool _isSelected;
        public bool IsSelected { get { return _isSelected; } set { if (_isSelected != value) { _isSelected = value; OnChanged("IsSelected"); } } }

        public string Alias { get; set; }
        public string Dir { get; set; }
        public int Port { get; set; }
        public string Desc { get; set; }
        public bool IsCoreApi { get; set; }

        private string _xmx;
        public string Xmx { get { return _xmx; } set { if (_xmx != value) { _xmx = value; OnChanged("Xmx"); } } }

        private string _state = "STOPPED";
        public string State
        {
            get { return _state; }
            set
            {
                if (_state != value)
                {
                    _state = value;
                    OnChanged("State");
                    OnChanged("StateDisplay");
                    OnChanged("StateBrush");
                    OnChanged("StateBgBrush");
                    OnChanged("CanStart");
                    OnChanged("CanStop");
                    OnChanged("CanRestart");
                    OnChanged("CanRebuild");
                }
            }
        }

        private string _pidText = "-";
        public string PidText { get { return _pidText; } set { if (_pidText != value) { _pidText = value; OnChanged("PidText"); } } }

        private string _ramText = "-";
        public string RamText { get { return _ramText; } set { if (_ramText != value) { _ramText = value; OnChanged("RamText"); } } }

        private bool _isBusy;
        public bool IsBusy
        {
            get { return _isBusy; }
            set
            {
                if (_isBusy != value)
                {
                    _isBusy = value;
                    OnChanged("IsBusy");
                    OnChanged("CanStart");
                    OnChanged("CanStop");
                    OnChanged("CanRestart");
                    OnChanged("CanRebuild");
                    OnChanged("StateDisplay");
                }
            }
        }

        public double RamMbValue { get; set; }

        public bool CanStart   { get { return !IsBusy && (State == "STOPPED" || State.StartsWith("EXT(")); } }
        public bool CanStop    { get { return !IsBusy && (State == "UP" || State == "STARTING" || State.StartsWith("EXT(")); } }
        public bool CanRestart { get { return !IsBusy && (State == "UP" || State == "STARTING" || State.StartsWith("EXT(")); } }
        public bool CanRebuild { get { return !IsBusy && State != "MISSING"; } }

        public string StateDisplay
        {
            get
            {
                if (IsBusy) return "处理中...";
                if (State == "UP") return "● 运行中";
                if (State == "STARTING") return "◐ 启动中";
                if (State.StartsWith("EXT(")) return "◈ IDEA占用";
                if (State == "MISSING") return "○ 未找到目录";
                return "○ 已停止";
            }
        }

        public Brush StateBrush
        {
            get
            {
                if (IsBusy) return new SolidColorBrush(Color.FromRgb(192, 132, 252));
                if (State == "UP") return new SolidColorBrush(Color.FromRgb(52, 211, 153));
                if (State == "STARTING") return new SolidColorBrush(Color.FromRgb(251, 191, 36));
                if (State.StartsWith("EXT(")) return new SolidColorBrush(Color.FromRgb(96, 165, 250));
                return new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }
        }

        public Brush StateBgBrush
        {
            get
            {
                if (IsBusy) return new SolidColorBrush(Color.FromArgb(40, 192, 132, 252));
                if (State == "UP") return new SolidColorBrush(Color.FromArgb(35, 52, 211, 153));
                if (State == "STARTING") return new SolidColorBrush(Color.FromArgb(35, 251, 191, 36));
                if (State.StartsWith("EXT(")) return new SolidColorBrush(Color.FromArgb(35, 96, 165, 250));
                return new SolidColorBrush(Color.FromArgb(25, 148, 163, 184));
            }
        }
    }

    internal static class TcpHelper
    {
        private const int AF_INET = 2;
        private const int TCP_TABLE_OWNER_PID_LISTENER = 3;

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint state;
            public uint localAddr;
            public uint localPort;
            public uint remoteAddr;
            public uint remotePort;
            public uint owningPid;
        }

        public static Dictionary<int, int> GetListeningPorts()
        {
            var map = new Dictionary<int, int>();
            int buffSize = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref buffSize, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
            if (buffSize <= 0) return map;

            IntPtr buff = Marshal.AllocHGlobal(buffSize);
            try
            {
                if (GetExtendedTcpTable(buff, ref buffSize, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0) == 0)
                {
                    int rowCount = Marshal.ReadInt32(buff);
                    IntPtr rowPtr = IntPtr.Add(buff, 4);
                    int rowSize = Marshal.SizeOf(typeof(MIB_TCPROW_OWNER_PID));
                    for (int i = 0; i < rowCount; i++)
                    {
                        var row = (MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(MIB_TCPROW_OWNER_PID));
                        int port = (int)(((row.localPort & 0xFF) << 8) | ((row.localPort & 0xFF00) >> 8));
                        if (!map.ContainsKey(port))
                            map[port] = (int)row.owningPid;
                        rowPtr = IntPtr.Add(rowPtr, rowSize);
                    }
                }
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(buff);
            }
            return map;
        }
    }

    public class WorkspaceEntry
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public override string ToString()
        {
            return string.Format("[{0}]  {1}", Name, Path);
        }
    }

    public class MainWindow : Window
    {
        private readonly string _toolsDir;
        private readonly string _scriptPath;
        private readonly string _firewallScriptPath;
        private readonly string _configPath;
        private readonly string _pidsDir;
        private readonly string _logsDir;
        private readonly string _cacheDir;

        private string _panelName = "Macherll";
        private string _currentWorkspace = "";
        private readonly List<WorkspaceEntry> _workspaces = new List<WorkspaceEntry>();
        private bool _suppressWsEvent = false;

        private readonly ObservableCollection<ServiceItem> _services = new ObservableCollection<ServiceItem>();
        private readonly StringBuilder _consoleLog = new StringBuilder();
        private readonly object _consoleLock = new object();

        private TextBlock _headerTitleText;
        private ComboBox _workspaceCombo;
        private ComboBox _profileCombo;
        private CheckBox _lazyCheck;
        private TextBlock _summaryText;
        private ComboBox _logSourceCombo;
        private TextBox _logFilterBox;
        private CheckBox _autoScrollCheck;
        private TextBox _logBox;
        private TextBlock _statusBarText;

        private DispatcherTimer _refreshTimer;
        private int _refreshing = 0;
        private string _lastLogRendered = "";

        // 调色板 (Modern Dark Slate)
        private static readonly Brush BgWindow = BrushHex("#0F131A");
        private static readonly Brush BgCard   = BrushHex("#171C26");
        private static readonly Brush BgHeader = BrushHex("#1D2432");
        private static readonly Brush BgInput  = BrushHex("#111620");
        private static readonly Brush BorderC  = BrushHex("#2A3346");
        private static readonly Brush TextMain = BrushHex("#E6EDF7");
        private static readonly Brush TextSub  = BrushHex("#8B98B0");
        private static readonly Brush Accent   = BrushHex("#3B82F6");
        private static readonly Brush GreenBtn = BrushHex("#10B981");
        private static readonly Brush RedBtn   = BrushHex("#EF4444");
        private static readonly Brush AmberBtn = BrushHex("#D97706");
        private static readonly Brush SubtleBtn = BrushHex("#252F42");

        private static SolidColorBrush BrushHex(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        public MainWindow()
        {
            _toolsDir           = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            _scriptPath         = Path.Combine(_toolsDir, "macherll-dev.ps1");
            _firewallScriptPath = Path.Combine(_toolsDir, "allow-firewall.ps1");
            _configPath         = Path.Combine(_toolsDir, "panel.cfg");
            _pidsDir            = Path.Combine(_toolsDir, ".runtime", "pids");
            _logsDir            = Path.Combine(_toolsDir, ".runtime", "logs");
            _cacheDir           = Path.Combine(_toolsDir, ".openj9-cache");

            LoadConfig();
            InitServices();
            BuildUi();
            ApplyPanelName();
            SyncWorkspaceCombo();

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _refreshTimer.Tick += (s, e) => RefreshStatusAsync();
            _refreshTimer.Start();

            Loaded += (s, e) => RefreshStatusAsync();
        }

        private void LoadConfig()
        {
            string fallbackWs = Directory.GetParent(_toolsDir) != null ? Directory.GetParent(_toolsDir).FullName : _toolsDir;
            _workspaces.Clear();

            if (File.Exists(_configPath))
            {
                try
                {
                    foreach (var raw in File.ReadAllLines(_configPath, Encoding.UTF8))
                    {
                        int eq = raw.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = raw.Substring(0, eq).Trim();
                        string v = raw.Substring(eq + 1).Trim();
                        if (k == "PanelName" && !string.IsNullOrEmpty(v)) _panelName = v;
                        else if (k == "Workspace" && !string.IsNullOrEmpty(v)) _currentWorkspace = v;
                        else if (k == "Workspaces" && !string.IsNullOrEmpty(v))
                        {
                            foreach (var part in v.Split(new[] { ";;" }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                int sep = part.IndexOf('|');
                                if (sep > 0)
                                {
                                    string wn = part.Substring(0, sep).Trim();
                                    string wp = part.Substring(sep + 1).Trim();
                                    if (!string.IsNullOrEmpty(wp) && !_workspaces.Any(x => x.Path.Equals(wp, StringComparison.OrdinalIgnoreCase)))
                                        _workspaces.Add(new WorkspaceEntry { Name = wn, Path = wp });
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(_currentWorkspace) || !Directory.Exists(_currentWorkspace))
            {
                _currentWorkspace = fallbackWs;
            }
            if (!_workspaces.Any(x => x.Path.Equals(_currentWorkspace, StringComparison.OrdinalIgnoreCase)))
            {
                string defName = Path.GetFileName(_currentWorkspace.TrimEnd('\\'));
                if (string.IsNullOrEmpty(defName)) defName = "默认工作区";
                _workspaces.Insert(0, new WorkspaceEntry { Name = defName, Path = _currentWorkspace });
            }
            SaveConfig();
        }

        private void SaveConfig()
        {
            try
            {
                var lines = new List<string>
                {
                    "PanelName=" + _panelName,
                    "Workspace=" + _currentWorkspace,
                    "Workspaces=" + string.Join(";;", _workspaces.Select(w => w.Name.Replace("|", "").Replace(";;", "") + "|" + w.Path))
                };
                File.WriteAllLines(_configPath, lines, new UTF8Encoding(false));
            }
            catch { }
        }

        private void ApplyPanelName()
        {
            Title = _panelName + " 低内存服务控制台 (OpenJ9 JDK 8)";
            if (_headerTitleText != null)
                _headerTitleText.Text = _panelName + " 低内存联调控制台";
        }

        private void SyncWorkspaceCombo()
        {
            if (_workspaceCombo == null) return;
            _suppressWsEvent = true;
            try
            {
                _workspaceCombo.Items.Clear();
                int selIdx = 0;
                for (int i = 0; i < _workspaces.Count; i++)
                {
                    _workspaceCombo.Items.Add(_workspaces[i]);
                    if (_workspaces[i].Path.Equals(_currentWorkspace, StringComparison.OrdinalIgnoreCase))
                        selIdx = i;
                }
                if (_workspaceCombo.Items.Count > 0)
                    _workspaceCombo.SelectedIndex = selIdx;
            }
            finally
            {
                _suppressWsEvent = false;
            }
        }

        private void InitServices()
        {
            _services.Add(new ServiceItem { Alias = "oms",      Dir = "borurio-oms-api",         Port = 9090, Xmx = "384m", Desc = "OMS 接口",        IsCoreApi = true,  IsSelected = true });
            _services.Add(new ServiceItem { Alias = "wms",      Dir = "borurio-wms-api",         Port = 9091, Xmx = "384m", Desc = "WMS 接口",        IsCoreApi = true,  IsSelected = true });
            _services.Add(new ServiceItem { Alias = "order",    Dir = "borurio-order-server",    Port = 9092, Xmx = "384m", Desc = "订单服务",        IsCoreApi = true,  IsSelected = true });
            _services.Add(new ServiceItem { Alias = "storage",  Dir = "borurio-storage-server",  Port = 9093, Xmx = "384m", Desc = "仓储服务",        IsCoreApi = true,  IsSelected = true });
            _services.Add(new ServiceItem { Alias = "platform", Dir = "borurio-platform-server", Port = 9095, Xmx = "512m", Desc = "平台对接(HanLP)", IsCoreApi = true,  IsSelected = true });
            _services.Add(new ServiceItem { Alias = "tms",      Dir = "borurio-tms-api",         Port = 9096, Xmx = "384m", Desc = "TMS 接口",        IsCoreApi = true,  IsSelected = true });
            _services.Add(new ServiceItem { Alias = "cronjob",  Dir = "borurio-cronjob-server",  Port = 9094, Xmx = "384m", Desc = "定时任务",        IsCoreApi = false, IsSelected = false });
            _services.Add(new ServiceItem { Alias = "erp",      Dir = "borurio-erp-api",         Port = 8080, Xmx = "384m", Desc = "ERP 接口",        IsCoreApi = false, IsSelected = false });
            _services.Add(new ServiceItem { Alias = "erpcron",  Dir = "borurio-erp-cron",        Port = 8081, Xmx = "384m", Desc = "ERP 定时任务",    IsCoreApi = false, IsSelected = false });
            _services.Add(new ServiceItem { Alias = "pos",      Dir = "borurio-pos-server",      Port = 9999, Xmx = "384m", Desc = "POS 服务",        IsCoreApi = false, IsSelected = false });
        }

        private void BuildUi()
        {
            Title = "Macherll 低内存服务控制台 (OpenJ9 JDK 8)";
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MacherllPanel.ico"))
                {
                    if (s != null)
                    {
                        var ms = new MemoryStream();
                        s.CopyTo(ms);
                        ms.Position = 0;
                        Icon = BitmapFrame.Create(ms);
                    }
                }
            }
            catch { }
            Width = 1080;
            Height = 760;
            MinWidth = 900;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BgWindow;
            Foreground = TextMain;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            FontSize = 13;

            var root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });               // 0 Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });               // 1 Toolbar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star), MinHeight = 220 }); // 2 Table
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });             // 3 Splitter
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.95, GridUnitType.Star), MinHeight = 150 }); // 4 Logs
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });               // 5 Footer

            // ---- Row 0: Header ----
            var headerCard = new Border
            {
                Background = BgCard,
                BorderBrush = BorderC,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _headerTitleText = new TextBlock
            {
                Text = _panelName + " 低内存联调控制台",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextMain,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(_headerTitleText);
            var btnRenamePanel = MakeSmallButton("✏ 改名", SubtleBtn, (s, e) => PromptRenamePanel());
            btnRenamePanel.Margin = new Thickness(10, 0, 0, 0);
            btnRenamePanel.ToolTip = "自定义控制台名称（发给同事可改成自己的名字）";
            titleRow.Children.Add(btnRenamePanel);
            titleStack.Children.Add(titleRow);

            var wsRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 0, 0) };
            wsRow.Children.Add(new TextBlock { Text = "工作区:", Foreground = TextSub, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _workspaceCombo = new ComboBox
            {
                Width = 370,
                Height = 26,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _workspaceCombo.SelectionChanged += (s, e) =>
            {
                if (_suppressWsEvent) return;
                var sel = _workspaceCombo.SelectedItem as WorkspaceEntry;
                if (sel != null)
                {
                    _currentWorkspace = sel.Path;
                    SaveConfig();
                    AppendConsole("已切换工作区: [" + sel.Name + "] " + sel.Path);
                    RefreshStatusAsync();
                }
            };
            wsRow.Children.Add(_workspaceCombo);

            var btnPickWs = MakeSmallButton("📂 选择工作区", Accent, (s, e) => PromptAddWorkspace());
            btnPickWs.Foreground = Brushes.White;
            btnPickWs.ToolTip = "选择代码根目录并自定义工作区名称";
            wsRow.Children.Add(btnPickWs);

            var btnRenameWs = MakeSmallButton("命名工作区", SubtleBtn, (s, e) => PromptRenameCurrentWorkspace());
            btnRenameWs.ToolTip = "重命名当前工作区";
            wsRow.Children.Add(btnRenameWs);

            var btnDelWs = MakeSmallButton("删除", SubtleBtn, (s, e) => DeleteCurrentWorkspace());
            btnDelWs.ToolTip = "从下拉列表中移除当前工作区（不会删磁盘文件）";
            wsRow.Children.Add(btnDelWs);

            titleStack.Children.Add(wsRow);
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            var summaryBorder = new Border
            {
                Background = BgHeader,
                BorderBrush = BorderC,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 6, 12, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            _summaryText = new TextBlock
            {
                Text = "正在检测服务状态...",
                FontSize = 12.5,
                Foreground = BrushHex("#93C5FD"),
                FontWeight = FontWeights.Medium
            };
            summaryBorder.Child = _summaryText;
            Grid.SetColumn(summaryBorder, 1);
            headerGrid.Children.Add(summaryBorder);

            headerCard.Child = headerGrid;
            Grid.SetRow(headerCard, 0);
            root.Children.Add(headerCard);

            // ---- Row 1: Toolbar ----
            var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10), VerticalAlignment = VerticalAlignment.Center };

            var btnStartSel = MakeButton("▶ 启动选中", GreenBtn, (s, e) => StartSelectedAsync());
            var btnStopSel  = MakeButton("■ 停止选中", SubtleBtn, (s, e) => StopSelectedAsync());
            var btnStartApi = MakeButton("⚡ 一键启常用6个(API)", Accent, (s, e) => StartCoreApiAsync());
            var btnStopAll  = MakeButton("⏹ 全部停止", RedBtn, async (s, e) => await RunScriptAsync("stop", new[] { "all" }, null));
            var btnRefresh  = MakeButton("↻ 刷新", SubtleBtn, (s, e) => RefreshStatusAsync());
            var btnCache    = MakeButton("缓存状态", SubtleBtn, (s, e) => ShowCacheStatsAsync());
            var btnFirewall = MakeButton("🛡 放行防火墙", SubtleBtn, (s, e) => AllowFirewall());
            btnFirewall.ToolTip = "首次在电脑上使用前点一次，允许局域网前端访问 OpenJ9 服务";

            toolbar.Children.Add(btnStartSel);
            toolbar.Children.Add(btnStopSel);
            toolbar.Children.Add(btnStartApi);
            toolbar.Children.Add(btnStopAll);
            toolbar.Children.Add(btnRefresh);
            toolbar.Children.Add(btnCache);
            toolbar.Children.Add(btnFirewall);

            // Profile & Lazy controls
            var optPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            optPanel.Children.Add(new TextBlock { Text = "环境:", Foreground = TextSub, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            _profileCombo = new ComboBox
            {
                Width = 74,
                Height = 28,
                SelectedIndex = 0,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _profileCombo.Items.Add("dev");
            _profileCombo.Items.Add("test");
            optPanel.Children.Add(_profileCombo);

            _lazyCheck = new CheckBox
            {
                Content = "懒加载(极限省内存)",
                IsChecked = false,
                Foreground = TextMain,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                ToolTip = "默认关闭以保证接口响应最快；仅在极度缺内存时勾选"
            };
            optPanel.Children.Add(_lazyCheck);
            toolbar.Children.Add(optPanel);

            Grid.SetRow(toolbar, 1);
            root.Children.Add(toolbar);

            // ---- Row 2: Service List Table ----
            var tableCard = new Border
            {
                Background = BgCard,
                BorderBrush = BorderC,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(0)
            };
            var tableGrid = new Grid();
            tableGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tableGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Column Header
            var colHeader = new Border
            {
                Background = BgHeader,
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                Padding = new Thickness(12, 8, 12, 8),
                BorderBrush = BorderC,
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            var hdrGrid = MakeRowGrid();
            var selectAllChk = new CheckBox { VerticalAlignment = VerticalAlignment.Center, ToolTip = "全选/取消全选" };
            selectAllChk.Click += (s, e) =>
            {
                bool v = selectAllChk.IsChecked == true;
                foreach (var it in _services) it.IsSelected = v;
            };
            Grid.SetColumn(selectAllChk, 0); hdrGrid.Children.Add(selectAllChk);
            AddHeaderLabel(hdrGrid, 1, "服务");
            AddHeaderLabel(hdrGrid, 2, "端口");
            AddHeaderLabel(hdrGrid, 3, "状态");
            AddHeaderLabel(hdrGrid, 4, "PID");
            AddHeaderLabel(hdrGrid, 5, "内存(WS)");
            AddHeaderLabel(hdrGrid, 6, "Xmx上限");
            AddHeaderLabel(hdrGrid, 7, "操作");
            colHeader.Child = hdrGrid;
            Grid.SetRow(colHeader, 0);
            tableGrid.Children.Add(colHeader);

            var listScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var rowsPanel = new StackPanel();
            foreach (var svc in _services)
            {
                var rowBorder = new Border
                {
                    BorderBrush = BorderC,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(12, 6, 12, 6),
                    Background = Brushes.Transparent,
                    Child = BuildServiceRowVisual(svc)
                };
                rowsPanel.Children.Add(rowBorder);
            }
            listScroll.Content = rowsPanel;
            Grid.SetRow(listScroll, 1);
            tableGrid.Children.Add(listScroll);

            tableCard.Child = tableGrid;
            Grid.SetRow(tableCard, 2);
            root.Children.Add(tableCard);

            // ---- Row 3: Splitter ----
            var splitter = new GridSplitter
            {
                Height = 6,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.SizeNS
            };
            Grid.SetRow(splitter, 3);
            root.Children.Add(splitter);

            // ---- Row 4: Live Log Viewer ----
            var logCard = new Border
            {
                Background = BgCard,
                BorderBrush = BorderC,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8)
            };
            var logGrid = new Grid();
            logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            logGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var logBar = new Border
            {
                Background = BgHeader,
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                Padding = new Thickness(10, 6, 10, 6),
                BorderBrush = BorderC,
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            var logBarDock = new DockPanel();

            var leftLogPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            leftLogPanel.Children.Add(new TextBlock { Text = "日志视图:", Foreground = TextSub, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });

            _logSourceCombo = new ComboBox { Width = 140, Height = 26, VerticalContentAlignment = VerticalAlignment.Center };
            _logSourceCombo.Items.Add("[控制台操作日志]");
            foreach (var s in _services) _logSourceCombo.Items.Add(s.Alias + " (" + s.Port + ")");
            _logSourceCombo.SelectedIndex = 0;
            _logSourceCombo.SelectionChanged += (s, e) => { _lastLogRendered = ""; RefreshCurrentLogView(); };
            leftLogPanel.Children.Add(_logSourceCombo);

            leftLogPanel.Children.Add(new TextBlock { Text = "过滤:", Foreground = TextSub, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 5, 0) });
            _logFilterBox = new TextBox
            {
                Width = 150,
                Height = 25,
                Background = BgInput,
                Foreground = TextMain,
                BorderBrush = BorderC,
                CaretBrush = TextMain,
                Padding = new Thickness(6, 2, 6, 2),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _logFilterBox.TextChanged += (s, e) => { _lastLogRendered = ""; RefreshCurrentLogView(); };
            leftLogPanel.Children.Add(_logFilterBox);

            _autoScrollCheck = new CheckBox
            {
                Content = "自动滚底",
                IsChecked = true,
                Foreground = TextSub,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            leftLogPanel.Children.Add(_autoScrollCheck);
            DockPanel.SetDock(leftLogPanel, Dock.Left);
            logBarDock.Children.Add(leftLogPanel);

            var rightLogPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            rightLogPanel.Children.Add(MakeSmallButton("清空视图", SubtleBtn, (s, e) => ClearCurrentLog()));
            rightLogPanel.Children.Add(MakeSmallButton("外部打开", SubtleBtn, (s, e) => OpenCurrentLogExternal()));
            DockPanel.SetDock(rightLogPanel, Dock.Right);
            logBarDock.Children.Add(rightLogPanel);

            logBar.Child = logBarDock;
            Grid.SetRow(logBar, 0);
            logGrid.Children.Add(logBar);

            _logBox = new TextBox
            {
                Background = BgInput,
                Foreground = BrushHex("#CBD5E1"),
                FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
                FontSize = 12,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 8, 10, 8),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.NoWrap
            };
            Grid.SetRow(_logBox, 1);
            logGrid.Children.Add(_logBox);

            logCard.Child = logGrid;
            Grid.SetRow(logCard, 4);
            root.Children.Add(logCard);

            // ---- Row 5: Footer ----
            var footer = new DockPanel { Margin = new Thickness(2, 8, 2, 0) };
            _statusBarText = new TextBlock
            {
                Text = "提示: 改代码后在 IDEA 按 Ctrl+F9 编译，再点「重启」即可；或直接点「编译重启」。关闭此面板不会停止已运行的后台服务。",
                FontSize = 11.5,
                Foreground = TextSub
            };
            footer.Children.Add(_statusBarText);
            Grid.SetRow(footer, 5);
            root.Children.Add(footer);

            Content = root;
            AppendConsole("面板已就绪。当前工作区: " + _currentWorkspace);
            if (_services.All(s => !Directory.Exists(Path.Combine(_currentWorkspace, s.Dir))))
            {
                AppendConsole("[提示] 当前工作区未检测到后端项目目录，请点击上方「📂 选择工作区」选择代码所在根目录。");
            }
        }

        // ================== 面板改名 / 工作区管理 / 防火墙 ==================
        private string ShowInputDialog(string title, string label, string defaultVal)
        {
            var dlg = new Window
            {
                Title = title,
                Width = 420,
                Height = 165,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = BgCard,
                Foreground = TextMain,
                FontFamily = FontFamily,
                FontSize = 13
            };
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock { Text = label, Foreground = TextSub, Margin = new Thickness(0, 0, 0, 8) });
            var tb = new TextBox
            {
                Text = defaultVal ?? "",
                Height = 30,
                Background = BgInput,
                Foreground = TextMain,
                BorderBrush = BorderC,
                CaretBrush = TextMain,
                Padding = new Thickness(8, 4, 8, 4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            tb.SelectAll();
            sp.Children.Add(tb);

            var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            string result = null;
            var okBtn = MakeButton("确定", Accent, (s, e) => { result = tb.Text.Trim(); dlg.DialogResult = true; dlg.Close(); });
            okBtn.IsDefault = true;
            var cancelBtn = MakeButton("取消", SubtleBtn, (s, e) => { dlg.DialogResult = false; dlg.Close(); });
            cancelBtn.IsCancel = true;
            cancelBtn.Margin = new Thickness(0);
            btnBar.Children.Add(okBtn);
            btnBar.Children.Add(cancelBtn);
            sp.Children.Add(btnBar);

            dlg.Content = sp;
            dlg.Loaded += (s, e) => tb.Focus();
            return dlg.ShowDialog() == true ? result : null;
        }

        private void PromptRenamePanel()
        {
            string val = ShowInputDialog("自定义面板名称", "输入新的控制台名称（例如自己的名字或团队名）:", _panelName);
            if (!string.IsNullOrEmpty(val))
            {
                _panelName = val;
                ApplyPanelName();
                SaveConfig();
                AppendConsole("面板名称已更新为: " + _panelName);
            }
        }

        private void PromptAddWorkspace()
        {
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.Description = "请选择存放后端项目的代码根目录（工作区）";
                if (Directory.Exists(_currentWorkspace)) fbd.SelectedPath = _currentWorkspace;
                if (fbd.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

                string chosen = fbd.SelectedPath.TrimEnd('\\');
                var existing = _workspaces.FirstOrDefault(w => w.Path.Equals(chosen, StringComparison.OrdinalIgnoreCase));
                string suggest = existing != null ? existing.Name : Path.GetFileName(chosen);
                if (string.IsNullOrEmpty(suggest)) suggest = "工作区";

                string wsName = ShowInputDialog("命名工作区", "给该工作区起个名字 (" + chosen + "):", suggest);
                if (string.IsNullOrEmpty(wsName)) return;

                if (existing != null)
                {
                    existing.Name = wsName;
                }
                else
                {
                    _workspaces.Add(new WorkspaceEntry { Name = wsName, Path = chosen });
                }
                _currentWorkspace = chosen;
                SaveConfig();
                SyncWorkspaceCombo();
                AppendConsole("已设置工作区: [" + wsName + "] " + chosen);
                RefreshStatusAsync();
            }
        }

        private void PromptRenameCurrentWorkspace()
        {
            var cur = _workspaces.FirstOrDefault(w => w.Path.Equals(_currentWorkspace, StringComparison.OrdinalIgnoreCase));
            if (cur == null) return;
            string wsName = ShowInputDialog("重命名工作区", "输入工作区新名称 (" + cur.Path + "):", cur.Name);
            if (!string.IsNullOrEmpty(wsName))
            {
                cur.Name = wsName;
                SaveConfig();
                SyncWorkspaceCombo();
                AppendConsole("工作区已重命名为: [" + wsName + "]");
            }
        }

        private void DeleteCurrentWorkspace()
        {
            if (_workspaces.Count <= 1)
            {
                MessageBox.Show("至少保留一个工作区。", _panelName + " 控制台", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var cur = _workspaces.FirstOrDefault(w => w.Path.Equals(_currentWorkspace, StringComparison.OrdinalIgnoreCase));
            if (cur == null) return;
            _workspaces.Remove(cur);
            _currentWorkspace = _workspaces[0].Path;
            SaveConfig();
            SyncWorkspaceCombo();
            AppendConsole("已移除工作区记录: " + cur.Name);
            RefreshStatusAsync();
        }

        private void AllowFirewall()
        {
            if (!File.Exists(_firewallScriptPath))
            {
                MessageBox.Show("未找到 allow-firewall.ps1 脚本。", _panelName + " 控制台", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File " + Quote(_firewallScriptPath),
                    Verb = "runas",
                    UseShellExecute = true
                };
                Process.Start(psi);
                AppendConsole("已请求管理员权限放行 Windows 防火墙...");
            }
            catch (Exception ex)
            {
                AppendConsole("[防火墙] 已取消或失败: " + ex.Message);
            }
        }

        private static Grid MakeRowGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });  // 0 checkbox
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(245) }); // 1 name+desc
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });  // 2 port
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(106) }); // 3 state
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });  // 4 pid
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });  // 5 ram
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });  // 6 xmx
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 7 actions
            return g;
        }

        private static void AddHeaderLabel(Grid g, int col, string text)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = TextSub,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(tb, col);
            g.Children.Add(tb);
        }

        private UIElement BuildServiceRowVisual(ServiceItem item)
        {
            var g = MakeRowGrid();

            // 0. Checkbox
            var chk = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
            chk.SetBinding(CheckBox.IsCheckedProperty, new Binding("IsSelected") { Source = item, Mode = BindingMode.TwoWay });
            Grid.SetColumn(chk, 0);
            g.Children.Add(chk);

            // 1. Name + Desc
            var namePanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            namePanel.Children.Add(new TextBlock { Text = item.Alias, FontWeight = FontWeights.SemiBold, Foreground = TextMain, FontSize = 13.5 });
            namePanel.Children.Add(new TextBlock { Text = item.Desc, Foreground = TextSub, FontSize = 11 });
            Grid.SetColumn(namePanel, 1);
            g.Children.Add(namePanel);

            // 2. Port
            var portTb = new TextBlock { Text = item.Port.ToString(), Foreground = BrushHex("#94A3B8"), FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(portTb, 2);
            g.Children.Add(portTb);

            // 3. State Badge
            var badge = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.SetBinding(Border.BackgroundProperty, new Binding("StateBgBrush") { Source = item });
            var badgeTb = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium };
            badgeTb.SetBinding(TextBlock.TextProperty, new Binding("StateDisplay") { Source = item });
            badgeTb.SetBinding(TextBlock.ForegroundProperty, new Binding("StateBrush") { Source = item });
            badge.Child = badgeTb;
            Grid.SetColumn(badge, 3);
            g.Children.Add(badge);

            // 4. PID
            var pidTb = new TextBlock { Foreground = TextSub, FontFamily = new FontFamily("Consolas"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            pidTb.SetBinding(TextBlock.TextProperty, new Binding("PidText") { Source = item });
            Grid.SetColumn(pidTb, 4);
            g.Children.Add(pidTb);

            // 5. RAM
            var ramTb = new TextBlock { Foreground = BrushHex("#A7F3D0"), FontFamily = new FontFamily("Consolas"), FontSize = 12.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
            ramTb.SetBinding(TextBlock.TextProperty, new Binding("RamText") { Source = item });
            Grid.SetColumn(ramTb, 5);
            g.Children.Add(ramTb);

            // 6. Xmx selector
            var xmxCombo = new ComboBox { Width = 68, Height = 25, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
            foreach (var v in new[] { "192m", "256m", "384m", "512m", "768m" }) xmxCombo.Items.Add(v);
            xmxCombo.SetBinding(ComboBox.SelectedItemProperty, new Binding("Xmx") { Source = item, Mode = BindingMode.TwoWay });
            Grid.SetColumn(xmxCombo, 6);
            g.Children.Add(xmxCombo);

            // 7. Action buttons
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var bStart = MakeRowBtn("启动", GreenBtn, (s, e) => RunServiceActionAsync("start", item, false));
            bStart.SetBinding(Button.IsEnabledProperty, new Binding("CanStart") { Source = item });

            var bStop = MakeRowBtn("停止", RedBtn, (s, e) => RunServiceActionAsync("stop", item, false));
            bStop.SetBinding(Button.IsEnabledProperty, new Binding("CanStop") { Source = item });

            var bRestart = MakeRowBtn("重启", SubtleBtn, (s, e) => RunServiceActionAsync("restart", item, false));
            bRestart.SetBinding(Button.IsEnabledProperty, new Binding("CanRestart") { Source = item });

            var bRebuild = MakeRowBtn("编译重启", AmberBtn, (s, e) => RunServiceActionAsync("restart", item, true));
            bRebuild.SetBinding(Button.IsEnabledProperty, new Binding("CanRebuild") { Source = item });
            bRebuild.ToolTip = "先执行 mvn compile 编译最新代码，再启动/重启此服务";

            var bLog = MakeRowBtn("日志", SubtleBtn, (s, e) => SelectServiceLog(item.Alias));

            actions.Children.Add(bStart);
            actions.Children.Add(bStop);
            actions.Children.Add(bRestart);
            actions.Children.Add(bRebuild);
            actions.Children.Add(bLog);

            Grid.SetColumn(actions, 7);
            g.Children.Add(actions);

            return g;
        }

        private static Button MakeButton(string text, Brush bg, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            ApplyRoundedButtonTemplate(btn, 5);
            btn.Click += onClick;
            return btn;
        }

        private static Button MakeSmallButton(string text, Brush bg, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = TextMain,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            ApplyRoundedButtonTemplate(btn, 4);
            btn.Click += onClick;
            return btn;
        }

        private static Button MakeRowBtn(string text, Brush bg, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 3.5, 8, 3.5),
                Margin = new Thickness(0, 0, 5, 0),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            ApplyRoundedButtonTemplate(btn, 4);
            btn.Click += onClick;
            return btn;
        }

        private static void ApplyRoundedButtonTemplate(Button btn, double radius)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "bd");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            template.VisualTree = border;

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.38));
            template.Triggers.Add(disabledTrigger);

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85));
            template.Triggers.Add(hoverTrigger);

            btn.Template = template;
        }

        // ================== 状态刷新 ==================
        private async void RefreshStatusAsync()
        {
            if (Interlocked.Exchange(ref _refreshing, 1) == 1) return;
            try
            {
                var snapshot = await Task.Run(() => CollectStatusSnapshot());

                int running = 0;
                double totalRam = 0;

                foreach (var item in _services)
                {
                    ServiceSnapshot ss;
                    if (snapshot.Items.TryGetValue(item.Alias, out ss))
                    {
                        item.State = ss.State;
                        item.PidText = ss.PidText;
                        item.RamText = ss.RamText;
                        item.RamMbValue = ss.RamMb;
                        if (ss.IsManagedRunning)
                        {
                            running++;
                            totalRam += ss.RamMb;
                        }
                    }
                }

                string cacheStr = snapshot.CacheSizeMb > 0 ? string.Format("{0:N0} MB", snapshot.CacheSizeMb) : "未创建";
                _summaryText.Text = string.Format("OpenJ9 运行中: {0} 个  |  合计工作集: {1:N0} MB  |  共享类缓存: {2}", running, totalRam, cacheStr);

                RefreshCurrentLogView();
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _refreshing, 0);
            }
        }

        private class ServiceSnapshot
        {
            public string State;
            public string PidText;
            public string RamText;
            public double RamMb;
            public bool IsManagedRunning;
        }

        private class FullSnapshot
        {
            public Dictionary<string, ServiceSnapshot> Items = new Dictionary<string, ServiceSnapshot>();
            public double CacheSizeMb;
        }

        private FullSnapshot CollectStatusSnapshot()
        {
            var res = new FullSnapshot();
            var portMap = TcpHelper.GetListeningPorts();

            foreach (var item in _services)
            {
                var ss = new ServiceSnapshot { State = "STOPPED", PidText = "-", RamText = "-" };
                string pidFile = Path.Combine(_pidsDir, item.Alias + ".pid");
                Process managedProc = null;
                if (File.Exists(pidFile))
                {
                    try
                    {
                        int pid;
                        if (int.TryParse(File.ReadAllText(pidFile).Trim(), out pid))
                        {
                            var p = Process.GetProcessById(pid);
                            if (!p.HasExited && p.ProcessName.StartsWith("java", StringComparison.OrdinalIgnoreCase))
                                managedProc = p;
                        }
                    }
                    catch { }
                }

                if (managedProc != null)
                {
                    ss.IsManagedRunning = true;
                    ss.PidText = managedProc.Id.ToString();
                    double mb = managedProc.WorkingSet64 / (1024.0 * 1024.0);
                    ss.RamMb = mb;
                    ss.RamText = string.Format("{0:N0} MB", mb);
                    ss.State = portMap.ContainsKey(item.Port) ? "UP" : "STARTING";
                }
                else
                {
                    int extPid;
                    if (portMap.TryGetValue(item.Port, out extPid))
                    {
                        ss.State = "EXT(" + extPid + ")";
                        ss.PidText = extPid.ToString();
                        try
                        {
                            using (var ep = Process.GetProcessById(extPid))
                            {
                                double mb = ep.WorkingSet64 / (1024.0 * 1024.0);
                                ss.RamText = string.Format("{0:N0} MB*", mb);
                            }
                        }
                        catch { }
                    }
                    else if (!string.IsNullOrEmpty(item.Dir) && !Directory.Exists(Path.Combine(_currentWorkspace, item.Dir)))
                    {
                        ss.State = "MISSING";
                    }
                }
                res.Items[item.Alias] = ss;
            }

            try
            {
                if (Directory.Exists(_cacheDir))
                {
                    long bytes = Directory.GetFiles(_cacheDir).Sum(f => new FileInfo(f).Length);
                    res.CacheSizeMb = bytes / (1024.0 * 1024.0);
                }
            }
            catch { }

            return res;
        }

        // ================== 服务操作 ==================
        private async void StartSelectedAsync()
        {
            var selected = _services.Where(s => s.IsSelected && (s.State == "STOPPED" || s.State.StartsWith("EXT("))).ToList();
            if (selected.Count == 0)
            {
                AppendConsole("没有可启动的已勾选服务。");
                return;
            }
            var tasks = selected.Select(s => RunServiceActionInternalAsync("start", s, false)).ToArray();
            await Task.WhenAll(tasks);
        }

        private async void StopSelectedAsync()
        {
            var selected = _services.Where(s => s.IsSelected && (s.State == "UP" || s.State == "STARTING" || s.State.StartsWith("EXT("))).ToList();
            if (selected.Count == 0)
            {
                AppendConsole("没有正在运行的已勾选服务。");
                return;
            }
            bool hasExt = selected.Any(s => s.State.StartsWith("EXT("));
            await RunScriptAsync("stop", selected.Select(x => x.Alias).ToArray(), hasExt ? new[] { "-Force" } : null);
        }

        private async void StartCoreApiAsync()
        {
            var targets = _services.Where(s => s.IsCoreApi && (s.State == "STOPPED" || s.State.StartsWith("EXT("))).ToList();
            if (targets.Count == 0)
            {
                AppendConsole("常用 6 个 API 服务均已在运行。");
                return;
            }
            var tasks = targets.Select(s => RunServiceActionInternalAsync("start", s, false)).ToArray();
            await Task.WhenAll(tasks);
        }

        private async void RunServiceActionAsync(string action, ServiceItem item, bool rebuild)
        {
            await RunServiceActionInternalAsync(action, item, rebuild);
        }

        private async Task RunServiceActionInternalAsync(string action, ServiceItem item, bool rebuild)
        {
            bool isExt = item.State.StartsWith("EXT(");
            item.IsBusy = true;
            try
            {
                var extra = new List<string>();
                if (isExt) extra.Add("-Force");
                if (action == "start" || action == "restart")
                {
                    extra.Add("-Workspace"); extra.Add(_currentWorkspace);
                    string prof = (_profileCombo.SelectedItem ?? "dev").ToString();
                    extra.Add("-Profile"); extra.Add(prof);
                    if (!string.IsNullOrEmpty(item.Xmx))
                    {
                        extra.Add("-Xmx"); extra.Add(item.Xmx);
                    }
                    if (_lazyCheck.IsChecked == true) extra.Add("-Lazy");
                    if (rebuild) extra.Add("-Rebuild");
                }
                await RunScriptAsync(action, new[] { item.Alias }, extra.ToArray());
            }
            finally
            {
                item.IsBusy = false;
                RefreshStatusAsync();
            }
        }

        private async void ShowCacheStatsAsync()
        {
            _logSourceCombo.SelectedIndex = 0;
            await RunScriptAsync("cache", new string[0], null);
        }

        private async Task RunScriptAsync(string action, string[] targets, string[] extraArgs)
        {
            var psParts = new List<string> { "&", "'" + _scriptPath.Replace("'", "''") + "'", action };
            if (targets != null)
            {
                foreach (var t in targets) psParts.Add("'" + t.Replace("'", "''") + "'");
            }
            if (extraArgs != null)
            {
                foreach (var a in extraArgs) psParts.Add(a.StartsWith("-") ? a : "'" + a.Replace("'", "''") + "'");
            }
            string psCmd = "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; " + string.Join(" ", psParts);
            string cmdLine = "-NoProfile -ExecutionPolicy Bypass -Command " + Quote(psCmd);

            AppendConsole(string.Format("[{0:HH:mm:ss}] 执行: {1} {2} {3}",
                DateTime.Now, action, string.Join(" ", targets ?? new string[0]), string.Join(" ", extraArgs ?? new string[0])));

            await Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = cmdLine,
                        WorkingDirectory = Directory.Exists(_currentWorkspace) ? _currentWorkspace : _toolsDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    using (var p = Process.Start(psi))
                    {
                        p.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) AppendConsole(e.Data); };
                        p.ErrorDataReceived  += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) AppendConsole("[ERR] " + e.Data); };
                        p.BeginOutputReadLine();
                        p.BeginErrorReadLine();
                        // 只等 powershell.exe 进程本身退出，不要等被后台 java.exe 继承的 stdout 管道 EOF
                        while (!p.WaitForExit(150)) { }
                        Thread.Sleep(150);
                        try { p.CancelOutputRead(); } catch { }
                        try { p.CancelErrorRead(); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    AppendConsole("[异常] " + ex.Message);
                }
            });

            RefreshStatusAsync();
        }

        private static string Quote(string s)
        {
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        // ================== 日志查看 ==================
        private void SelectServiceLog(string alias)
        {
            for (int i = 1; i < _logSourceCombo.Items.Count; i++)
            {
                if (_logSourceCombo.Items[i].ToString().StartsWith(alias + " "))
                {
                    _logSourceCombo.SelectedIndex = i;
                    break;
                }
            }
        }

        private void AppendConsole(string line)
        {
            lock (_consoleLock)
            {
                _consoleLog.AppendLine(line);
                if (_consoleLog.Length > 60000)
                    _consoleLog.Remove(0, _consoleLog.Length - 40000);
            }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_logSourceCombo != null && _logSourceCombo.SelectedIndex == 0)
                    RefreshCurrentLogView();
            }));
        }

        private string GetSelectedLogAlias()
        {
            if (_logSourceCombo == null || _logSourceCombo.SelectedIndex <= 0) return null;
            string txt = _logSourceCombo.SelectedItem.ToString();
            int idx = txt.IndexOf(' ');
            return idx > 0 ? txt.Substring(0, idx) : txt;
        }

        private void RefreshCurrentLogView()
        {
            if (_logBox == null) return;
            string alias = GetSelectedLogAlias();
            string raw;
            if (alias == null)
            {
                lock (_consoleLock) { raw = _consoleLog.ToString(); }
            }
            else
            {
                raw = ReadTailText(Path.Combine(_logsDir, alias + ".log"), 65536);
                string errText = ReadTailText(Path.Combine(_logsDir, alias + ".err.log"), 16384);
                if (!string.IsNullOrWhiteSpace(errText))
                    raw = raw + "\r\n--- STDERR ---\r\n" + errText;
                if (string.IsNullOrEmpty(raw))
                    raw = "(暂无日志，请先启动 " + alias + ")";
            }

            string filter = (_logFilterBox.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(filter))
            {
                var lines = raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                    .Where(l => l.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                raw = string.Join("\r\n", lines);
            }

            if (raw != _lastLogRendered)
            {
                _lastLogRendered = raw;
                _logBox.Text = raw;
                if (_autoScrollCheck.IsChecked == true)
                    _logBox.ScrollToEnd();
            }
        }

        private static string ReadTailText(string path, int maxBytes)
        {
            if (!File.Exists(path)) return "";
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length == 0) return "";
                    long start = Math.Max(0, fs.Length - maxBytes);
                    fs.Seek(start, SeekOrigin.Begin);
                    int len = (int)(fs.Length - start);
                    byte[] buf = new byte[len];
                    int read = fs.Read(buf, 0, len);
                    return Encoding.UTF8.GetString(buf, 0, read);
                }
            }
            catch { return ""; }
        }

        private void ClearCurrentLog()
        {
            string alias = GetSelectedLogAlias();
            if (alias == null)
            {
                lock (_consoleLock) { _consoleLog.Clear(); }
            }
            else
            {
                try
                {
                    string f = Path.Combine(_logsDir, alias + ".log");
                    if (File.Exists(f)) File.WriteAllText(f, "");
                }
                catch { }
            }
            _lastLogRendered = "";
            RefreshCurrentLogView();
        }

        private void OpenCurrentLogExternal()
        {
            string alias = GetSelectedLogAlias();
            if (alias == null) return;
            string f = Path.Combine(_logsDir, alias + ".log");
            if (File.Exists(f))
            {
                try { Process.Start("notepad.exe", f); } catch { }
            }
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                try
                {
                    string logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".runtime", "logs");
                    Directory.CreateDirectory(logDir);
                    File.AppendAllText(Path.Combine(logDir, "panel-error.log"), DateTime.Now + "\r\n" + e.Exception + "\r\n\r\n");
                }
                catch { }
                MessageBox.Show("面板发生错误:\n" + e.Exception.Message, "Macherll 控制台", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            app.Run(new MainWindow());
        }
    }
}
