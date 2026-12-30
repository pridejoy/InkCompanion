using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Timer = System.Windows.Forms.Timer;

namespace InkCompanion;

internal sealed class Desk : Form
{
    private static readonly Color Pine = Color.FromArgb(16, 88, 77);
    private static readonly Color Coal = Color.FromArgb(21, 46, 47);
    private static readonly Color Grey = Color.FromArgb(84, 104, 101);
    private readonly Journal book;
    private readonly Options opt;
    private readonly Timer timer = new() { Interval = 30000 };
    private readonly NotifyIcon tray = new() { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application, Text = "工位猫 · InkCompanion" };
    private readonly PictureBox picture = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Label status = LabelAt("", 9, false), summary = LabelAt("", 10, true), statsText = LabelAt("", 10, false);
    private readonly Label paired = LabelAt("",9,false), last = LabelAt("",9,false);
    private readonly TextBox target = Field(22), tomorrow = Field(22), repo = Field(2048), id = Field(4);
    private readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox auto = new() { Text = "工作日自动发送（需保持程序运行）" };
    private readonly CheckBox yellow = new() { Text = "黑白黄屏" };
    private readonly NumericUpDown start = Hour(), end = Hour();
    private readonly Dictionary<string, Button> quests = [];
    private bool busy, importing, ready;
    private Frame? current;
    private DateTime clock = DateTime.Now, nextGit = DateTime.MinValue;
    private static NumericUpDown Hour() => new() { Maximum = 23, Minimum = 0 };
    private static TextBox Field(int max) => new() { BorderStyle = BorderStyle.FixedSingle, MaxLength = max };
    private static Label LabelAt(string text, float size, bool bold = false) => new()
    {
        Text = text, TextAlign = ContentAlignment.MiddleLeft, ForeColor = bold ? Coal : Grey,
        Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
    };

    private static T Put<T>(Control p,T child,int x,int y,int w,int h) where T:Control
    {
        child.SetBounds(x,y,w,h);
        p.Controls.Add(child);
        return child;
    }
    private static Button ActionButton(Control p, string title, int x, int y, int w, EventHandler action, bool primary = false)
    {
        var b = Put(p,new Button {
            Text = title, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = primary ? Pine : Color.White, ForeColor = primary ? Color.White : Coal
        },x,y,w,36);
        b.FlatAppearance.BorderColor = primary ? Pine : Color.FromArgb(189,208,201);
        b.Click += action;
        return b;
    }

    public Desk(Journal journal)
    {
        Icon = tray.Icon;
        book = journal; opt = journal.Load();
        Text = "工位猫    /    InkCompanion";
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI",10);
        ForeColor = Coal;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(245,247,242);
        ClientSize = new Size(932,620);
        AutoScroll = true;
        MaximizeBox = false;
        SuspendLayout();
        var panel = Put(this,new Panel { BackColor = BackColor },0,0,930,614);
        Put(panel,LabelAt("工位猫",20,true),25,10,130,50);
        Put(panel,LabelAt("INK COMPANION    /    4.2″     400 × 300",9,true),151,19,360,34);
        ActionButton(panel,"收至托盘",794,16,110,(_,_)=>ToTray());
        var border = Put(panel,new Panel{BackColor=Coal},26,79,428,328);
        Put(border,picture,14,14,400,300);
        mode.Items.AddRange(["上班 · 今日目标","专注 · 勿打扰","下班 · 明早第一步"]);
        mode.SelectedIndex = DateTime.Now.Hour >= opt.EndHour ? 2 : 0;
        Put(panel,mode,26,425,228,33);
        yellow.Checked = opt.Yellow;
        Put(panel,yellow,275,422,150,32);
        ActionButton(panel,"导出 PNG",26,466,124,(_,_) => Export());
        ActionButton(panel,"原传图网页 ↗",159,466,131,(_,_) => OpenPage());
        ActionButton(panel,"发送到墨水屏",299,466,155,async (_,_)=>await Transmit(false),true);
        Put(panel,last,26,513,438,32);
        var tabs = Put(panel,new TabControl(),479,76,428,467);
        TabPage Tab(string name)
        {
            var t = new TabPage(name) { BackColor = Color.White };
            tabs.TabPages.Add(t); return t;
        }
        Tasks(Tab("今日打卡"));
        Work(Tab("工作台"));
        Devices(Tab("蓝牙与定时"));
        status.BackColor=Color.FromArgb(227,237,229);
        status.Padding = new Padding(12,0,12,0);
        Put(panel,status,25,554,882,50);
        tray.DoubleClick += (_,_)=>ShowDesk();
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开工位猫",null,(_,_)=>ShowDesk());
        menu.Items.Add("退出",null,(_,_)=>Close());
        tray.ContextMenuStrip = menu;
        mode.SelectedIndexChanged += (_,_)=>RefreshDesk();
        yellow.CheckedChanged += (_,_)=>Save();
        timer.Tick += async (_,_)=>await Tick();
        Shown += async (_,_)=> {timer.Start(); await Tick();};
        FormClosing += (_,e)=> {
            if (busy && e.CloseReason == CloseReason.UserClosing) {e.Cancel=true;Info("蓝牙操作未结束，请稍候。");}
        };
        ready=true;
        ResumeLayout(true);
        Info("本地模式  ·  打卡和编辑只更新预览。首次使用可先导出 PNG 试传。");
        RefreshDesk();
    }

    private void Tasks(Control p)
    {
        Put(p,summary,19,15,380,32);
        Put(p,statsText,19,49,385,47);
        Put(p,LabelAt("完成一项，领取经验",11,true),19,105,380,31);
        int i=0;
        foreach (var q in Journal.Quests.Where(x=>x.Key!="git"))
        {
            quests[q.Key] = ActionButton(p,"",18+i%2*195,147+i/2*50,184,(_,_)=>{
                bool ok=book.Record(q.Key,DateTime.Now);
                Info(ok ? $"{q.Label}  +{q.Points} XP" : "该任务今天不能再领取。");
                RefreshDesk();
            });
            i++;
        }
        ActionButton(p,"撤销最近的打卡",213,247,184,(_,_)=>{
            Info(book.Undo(DateTime.Now) ? "已撤销今天最近一次手动打卡。" : "没有可以撤销的手动打卡。");
            RefreshDesk();
        });
        Put(p,LabelAt("养成路线",11,true),19,305,382,32);
        Put(p,LabelAt("每 100 XP 升一级。依次解锁咖啡杯、星星、小屋和皇冠。修复 Bug 可多次记录，其他手动任务每天一次。",9),19,338,379,77);
    }

    private void Work(Control p)
    {
        Put(p,LabelAt("今日目标",10,true),19,13,375,28);
        target.Text=opt.Goal;
        Put(p,target,19,48,377,33);
        Put(p,LabelAt("明早第一步",10,true),19,88,375,28);
        tomorrow.Text=opt.Tomorrow;
        Put(p,tomorrow,19,122,377,33);
        ActionButton(p,"把明早的留言设为今日目标",19,165,257,(_,_)=>{target.Text=tomorrow.Text;mode.SelectedIndex=0;});
        Put(p,LabelAt("本地 Git 仓库  /  可选",10,true),19,220,367,28);
        repo.Text=opt.Repo;repo.ReadOnly=true;
        Put(p,repo,19,256,377,34);
        ActionButton(p,"选择目录",19,300,115,async (_,_)=>{
            using var dlg=new FolderBrowserDialog { Description="选择要统计的 Git 仓库",UseDescriptionForTitle=true };
            if(dlg.ShowDialog()!=DialogResult.OK)return;
            repo.Text=dlg.SelectedPath; Save();await Import(true);
        });
        ActionButton(p,"取消关联",142,300,107,(_,_)=>{repo.Clear();Save();Info("已取消关联，历史经验保留。");});
        ActionButton(p,"立即统计",258,300,139,async (_,_)=>await Import(true),true);
        Put(p,LabelAt("每 15 分钟在本机统计一次。仅计当前分支今天由你提交的非合并记录，每笔 +5 XP。按 Git 邮箱匹配，按提交 ID 去重。",9),19,345,377,74);
        target.TextChanged += (_,_)=>Save();tomorrow.TextChanged += (_,_)=>Save();
    }

    private void Devices(Control p)
    {
        Put(p,LabelAt("蓝牙设备 ID",10,true),19,13,376,30);
        id.CharacterCasing=CharacterCasing.Upper;id.Text=opt.Id;
        Put(p,id,19,55,119,32);
        ActionButton(p,"检测并绑定",151,50,141,async (_,_)=>await Bind(),true);
        ActionButton(p,"解绑",303,50,92,(_,_)=>{if (!busy){id.Clear();Save();}});
        Put(p,paired,19,92,380,36);
        Put(p,LabelAt("从 EPD_XXXX 或 NRF_EPD_XXXX 取最后四位。请先断开网页连接。仅适用于匹配原网页协议的 400 × 300 三色屏。",9),19,127,380,76);
        Put(p,LabelAt("定时换图",11,true),19,212,380,30);
        start.Value=opt.StartHour;end.Value=opt.EndHour;
        Put(p,LabelAt("上班",10),19,252,45,30);Put(p,start,68,253,72,32);
        Put(p,LabelAt("点",10),145,252,31,30);
        Put(p,LabelAt("下班",10),211,252,45,30);Put(p,end,261,253,72,32);
        Put(p,LabelAt("点",10),338,252,31,30);
        auto.Checked=opt.Schedule; Put(p,auto,19,292,380,37);
        Put(p,LabelAt("按电脑本地时间执行，周一到周五各一次晨图和晚图。整点后十分钟内执行，错过不补发。手动关闭窗口会退出程序。",9),19,335,377,83);
        id.TextChanged+=(_,_)=>{opt.Binding="";auto.Checked=false;Save();};
        start.ValueChanged+=(_,_)=>Save();end.ValueChanged+=(_,_)=>Save();
        auto.CheckedChanged+=(_,_)=>Save();
    }

    private void Info(string text) { if(!IsDisposed)status.Text=text; }

    private void Save()
    {
        if(!ready)return;
        opt.Goal=target.Text;opt.Tomorrow=tomorrow.Text;opt.Yellow=yellow.Checked;
        opt.Id=id.Text;opt.Repo=repo.Text;
        opt.StartHour=(int)start.Value;opt.EndHour=(int)end.Value;
        if(opt.StartHour>=opt.EndHour){auto.Checked=false; Info("下班时间必须晚于上班时间，已关闭定时。");}
        opt.Schedule=auto.Checked && opt.Binding.Length>0;
        book.Save(opt);RefreshDesk();
    }

    private void RefreshDesk()
    {
        if (!ready || IsDisposed) return;
        var now = DateTime.Now;
        var s=book.Read(now);
        summary.Text=$"Lv.{s.Level}   {s.Title}     {s.Progress} / 100 XP     ·     累计 {s.Total}";
        statsText.Text=$"今天 +{s.Today} XP    ·    Git {s.Commits} 笔    ·    近 7 天活跃 {s.Days} 天\n最近打卡   {(s.Last.Length==0?"暂无":s.Last)}";
        foreach(var (key,b) in quests)
        {
            var q=Journal.Quests.Single(x=>x.Key==key);
            bool done=!q.Repeat && s.Done.Contains(key);
            b.Enabled=!done && (key!="ship" || now.DayOfWeek==DayOfWeek.Friday);
            b.Text=q.Label+(done?"   已完成":"   +"+q.Points);
        }
        bool bound=opt.Binding.Length>0;
        paired.Text=bound ? "已绑定  "+opt.Id+"    固件 / 驱动  "+opt.Binding[13..].Replace("-", " / ") : "尚未绑定，定时传图已关闭";
        auto.Enabled=bound && opt.StartHour<opt.EndHour;
        last.Text=book.Get("sentAt") is {Length:>0} when ? "最近发送  "+when : "预览不会自动写入墨水屏";
        current=Art.Render(opt,s,(Scene)mode.SelectedIndex,now);
        using var ms=new MemoryStream(current.Png);
        using var png=Image.FromStream(ms);
        var old=picture.Image;
        picture.Image=new Bitmap(png);
        old?.Dispose();
    }

    private async Task Import(bool manual)
    {
        if(importing)return;
        if(opt.Repo.Length==0){if(manual)Info("请先选择本地 Git 仓库。");return;}
        importing=true;
        string folder=opt.Repo;
        try
        {
            var now=DateTime.Now;
            var hashes=await Integration.Today(folder,now);
            if(IsDisposed||folder!=opt.Repo)return;
            var count=hashes.Count(hash=>book.Record("git",now,hash));
            if(manual || count>0) Info($"本次新增 {count} 笔提交，获得 {count*5} XP。");
            RefreshDesk();
        }
        catch(Exception ex){Info(ex.Message);}
        finally {importing=false;nextGit=DateTime.Now.AddMinutes(15);}
    }

    private async Task Bind()
    {
        if(busy)return;
        busy=true;id.Enabled=false;
        try
        {
            var token=await Integration.Ble(opt.Id,null,null,Info);
            if(!Regex.IsMatch(token,"^[A-F0-9]{12}-[A-F0-9]{2}-[A-F0-9]{2}$"))throw new IOException("设备响应格式异常");
            if(MessageBox.Show(this,$"设备 {opt.Id}    固件 0x{token[13..15]}    驱动 0x{token[16..]}\n请确认这是已用原网页传图的 400 × 300 三色屏。\n是否绑定？","核对设备",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)
            {Info("已取消绑定。");return;}
            opt.Binding=token;auto.Checked=false;Save();
            Info("已绑定。请先手动试传，确认屏幕显示正常后再开启定时。");
        }
        catch(Exception ex){Info(ex.Message);}
        finally {id.Enabled=true;busy=false;}
    }

    private async Task Transmit(bool scheduled)
    {
        if(busy){Info("蓝牙操作进行中。");return;}
        if(opt.Binding.Length==0){Info("请在“蓝牙与定时”中先绑定你的屏幕。");return;}
        if(DateTime.TryParse(book.Get("sentAt"),out var sent) && DateTime.Now < sent.AddMinutes(2))
        {Info("刚发送过图片，为保护电池，请稍后再试。");return;}
        RefreshDesk();
        var frame=current!;
        var hash=opt.Binding+Convert.ToHexString(SHA256.HashData(frame.Planes));
        if(scheduled && book.Get("sentHash")==hash){Info("画面没有变化，已跳过。");return;}
        busy=true;id.Enabled=false;
        try
        {
            if(!scheduled && MessageBox.Show(this,$"将用当前预览替换屏幕 {opt.Id} 的画面。继续吗？","发送图片",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            await Integration.Ble(opt.Id,opt.Binding,frame.Planes,Info);
            book.Put("sentAt",DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            book.Put("sentHash",hash);RefreshDesk();
            Info("已写入刷新指令。请等待墨水屏完成刷新。");
        }
        catch(Exception ex){Info("发送未确认："+ex.Message);}
        finally {busy=false;id.Enabled=true;}
    }

    private async Task Tick()
    {
        var now=DateTime.Now;
        if(now.Date!=clock.Date)RefreshDesk();
        clock=now;
        if(!importing && now>=nextGit && opt.Repo.Length>0)await Import(false);
        if(IsDisposed || busy || importing)return;
        now=DateTime.Now;
        if(Schedule.Due(opt,now,book.Get("slot")) is Scene scene)
        {
            book.Put("slot",Schedule.Slot(now));mode.SelectedIndex=(int)scene;
            await Transmit(true);
        }
    }

    private void Export()
    {
        using var save=new SaveFileDialog {Filter="PNG 图像|*.png",FileName=$"Ink-{DateTime.Now:yyyyMMdd-HHmm}-{(Scene)mode.SelectedIndex}.png"};
        if(save.ShowDialog()!=DialogResult.OK)return;
        try {File.WriteAllBytes(save.FileName,current!.Png);Info("已导出 400 × 300 PNG。");}
        catch(Exception ex){Info(ex.Message);}
    }
    private void OpenPage()
    {
        try {Process.Start(new ProcessStartInfo("https://shawge2014.github.io/epd/"){UseShellExecute=true});}
        catch(Exception ex){Info(ex.Message);}
    }
    private void ToTray(){tray.Visible=true;Hide();}
    private void ShowDesk(){Show();WindowState=FormWindowState.Normal;Activate();tray.Visible=false;}
    protected override void Dispose(bool disposing)
    {
        if(disposing) {timer.Dispose();tray.ContextMenuStrip?.Dispose();tray.Dispose();picture.Image?.Dispose();}
        base.Dispose(disposing);
    }
}
