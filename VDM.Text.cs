// VDM Text: fixes text typed in the wrong keyboard layout (ghbdtn -> привет) and changes letter case.
// Works locally: no network, no telemetry. The selected text is never written to disk.
// MIT License, https://github.com/pricklyvdm/vdm-text
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("VDM Text")]
[assembly: AssemblyDescription("Fix text typed in the wrong keyboard layout (RU/EN) and change letter case")]
[assembly: AssemblyProduct("VDM Text")]
[assembly: AssemblyCompany("pricklyvdm")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class TextRules
{
    public static string Layout(string input)
    {
        const string en = "`qwertyuiop[]asdfghjkl;'zxcvbnm,./";
        const string ru = "ёйцукенгшщзхъфывапролджэячсмитьбю.";
        // Choose a direction for the selection. Keep numbers and unrelated symbols.
        int latin = 0, cyrillic = 0;
        foreach (char ch in input) { if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) latin++; if ((ch >= 'а' && ch <= 'я') || (ch >= 'А' && ch <= 'Я') || ch == 'ё' || ch == 'Ё') cyrillic++; }
        string english = en + "~QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?";
        string russian = ru + "ЁЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,";
        string from = cyrillic > latin ? russian : english, to = cyrillic > latin ? english : russian;
        StringBuilder output = new StringBuilder();
        foreach (char ch in input)
        {
            int index = from.IndexOf(ch);
            if (index < 0) output.Append(ch);
            else output.Append(to[index]);
        }
        return output.ToString();
    }
    public static string Sentence(string input)
    {
        char[] value = input.ToLower(CultureInfo.GetCultureInfo("ru-RU")).ToCharArray();
        bool capital = true;
        for (int i=0;i<value.Length;i++)
        {
            if (char.IsLetter(value[i]) && capital) { value[i] = char.ToUpper(value[i],CultureInfo.GetCultureInfo("ru-RU")); capital=false; }
            if (value[i]=='.'||value[i]=='!'||value[i]=='?'||value[i]=='\n') capital=true;
        }
        return new string(value);
    }
    public static string Apply(string text, int action)
    {
        if(action==0) return Layout(text);
        if(action==1) return text.ToUpper(CultureInfo.GetCultureInfo("ru-RU"));
        if(action==2) return text.ToLower(CultureInfo.GetCultureInfo("ru-RU"));
        return Sentence(text);
    }
}

// Settings live in %LOCALAPPDATA%\VDM Text\settings.ini, so the exe can sit in any folder (even read-only).
static class Config
{
    public static readonly string[] HotkeyNames={"Alt+X","Ctrl+Alt+X","Ctrl+Shift+X","Alt+Q"};
    public static readonly uint[] HotkeyMods={0x4001,0x4003,0x4006,0x4001}; // MOD_NOREPEAT | Alt / Ctrl / Shift
    public static readonly uint[] HotkeyKeys={0x58,0x58,0x58,0x51};
    public const uint SettingsMods=0x4005, SettingsKey=0x58; // Alt+Shift+X
    public static int Hotkey;
    public static bool Preview;
    public static bool FirstRun;
    public static string Dir
    {
        get
        {
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VDM Text");
            try {Directory.CreateDirectory(dir);} catch {}
            return dir;
        }
    }
    static string FilePath {get {return Path.Combine(Dir,"settings.ini");}}
    public static string HotkeyName {get {return HotkeyNames[Hotkey];}}
    public static void Load()
    {
        FirstRun=!File.Exists(FilePath);
        if(FirstRun)return;
        try
        {
            foreach(string line in File.ReadAllLines(FilePath))
            {
                int eq=line.IndexOf('=');if(eq<0)continue;
                string key=line.Substring(0,eq).Trim(), value=line.Substring(eq+1).Trim();
                int n;
                if(key=="hotkey" && int.TryParse(value,out n) && n>=0 && n<HotkeyNames.Length)Hotkey=n;
                if(key=="preview")Preview=value=="1";
            }
        }
        catch {}
    }
    public static void Save()
    {
        try {File.WriteAllText(FilePath,"hotkey="+Hotkey+"\r\npreview="+(Preview?"1":"0")+"\r\n");} catch {}
    }
}

// Autostart is a single per-user Run entry, switched by the checkbox in settings. No services, no scheduled tasks.
static class AutoStart
{
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run", Name="VDM Text";
    static string Command {get {return "\""+Application.ExecutablePath+"\" --startup";}}
    public static bool Enabled
    {
        get {try {using(RegistryKey key=Registry.CurrentUser.OpenSubKey(RunKey)) {return key!=null && key.GetValue(Name)!=null;}} catch {return false;}}
    }
    public static void Set(bool on)
    {
        using(RegistryKey key=Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if(on)key.SetValue(Name,Command,RegistryValueKind.String);
            else if(key.GetValue(Name)!=null)key.DeleteValue(Name,false);
        }
    }
    // If the user moved the exe, point the existing entry at the new location.
    public static void Refresh()
    {
        try
        {
            using(RegistryKey key=Registry.CurrentUser.OpenSubKey(RunKey,true))
            {
                if(key==null)return;
                string current=key.GetValue(Name) as string;
                if(current!=null && !string.Equals(current,Command,StringComparison.OrdinalIgnoreCase))key.SetValue(Name,Command,RegistryValueKind.String);
            }
        }
        catch {}
    }
}

static class Native
{
    [DllImport("user32.dll", SetLastError=true)] public static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint n, INPUT[] inputs,int size);
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION data; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public KEY key; [FieldOffset(0)] public MOUSE mouse; }
    [StructLayout(LayoutKind.Sequential)] struct KEY { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSE { public int x,y; public uint data,flags,time; public UIntPtr extra; }
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code,uint type);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("kernel32.dll", SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h,int flags,StringBuilder name,ref int size);
    [DllImport("advapi32.dll", SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
    [DllImport("advapi32.dll", SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int cls,out int info,int size,out int ret);
    // Windows 11 rounded corners; silently ignored on Windows 10.
    public static void RoundCorners(IntPtr hwnd) { try {int round=2;DwmSetWindowAttribute(hwnd,33,ref round,4);} catch {} }
    // Real scan codes: some apps (Qt, Electron, remote desktops) ignore keys sent with scan=0.
    static INPUT Key(ushort vk,bool up) { return new INPUT {type=1,data=new UNION {key=new KEY {vk=vk,scan=(ushort)MapVirtualKey(vk,0),flags=up?2u:0u}}}; }
    public static bool Chord(ushort key)
    {
        INPUT[] input={Key(0x11,false),Key(key,false),Key(key,true),Key(0x11,true)};
        return SendInput(4,input,Marshal.SizeOf(typeof(INPUT)))==4;
    }
    // The hotkey is swallowed by RegisterHotKey, so the target window sees a lone Alt press and opens its menu bar on release.
    // An unassigned key (0xE8) between Alt down and Alt up cancels that menu activation, then Ctrl+C reaches the text.
    public static void MaskAltMenu()
    {
        INPUT[] input={new INPUT {type=1,data=new UNION {key=new KEY {vk=0xE8}}},new INPUT {type=1,data=new UNION {key=new KEY {vk=0xE8,flags=2u}}}};
        SendInput(2,input,Marshal.SizeOf(typeof(INPUT)));
    }
    public static bool ModifiersDown() { return GetAsyncKeyState(0x10)<0 || GetAsyncKeyState(0x11)<0 || GetAsyncKeyState(0x12)<0 || GetAsyncKeyState(0x5B)<0 || GetAsyncKeyState(0x5C)<0; }
    static bool Elevated(IntPtr process)
    {
        IntPtr token;
        if(!OpenProcessToken(process,0x0008,out token))return Marshal.GetLastWin32Error()==5;
        try {int value,size;return GetTokenInformation(token,20,out value,4,out size) && value!=0;} finally {CloseHandle(token);}
    }
    public static bool SelfElevated() { return Elevated(Process.GetCurrentProcess().Handle); }
    // Process name and admin flag of the window, used for clear messages and error.log.
    public static string Describe(IntPtr hwnd,out bool elevated)
    {
        elevated=false; uint pid; GetWindowThreadProcessId(hwnd,out pid);
        IntPtr h=OpenProcess(0x1000,false,pid);
        if(h==IntPtr.Zero)return "pid "+pid;
        try
        {
            elevated=Elevated(h);
            StringBuilder name=new StringBuilder(1024); int size=name.Capacity;
            return QueryFullProcessImageName(h,0,name,ref size)?Path.GetFileName(name.ToString()):"pid "+pid;
        }
        finally {CloseHandle(h);}
    }
}

sealed class HotkeyWindow : NativeWindow, IDisposable
{
    public Action Pressed;
    public Action Settings;
    public HotkeyWindow() { CreateHandle(new CreateParams()); }
    protected override void WndProc(ref Message m) { if(m.Msg==0x0312) {if(m.WParam.ToInt32()==2) {if(Settings!=null)Settings();} else if(Pressed!=null) Pressed();} base.WndProc(ref m); }
    public void Dispose() { Native.UnregisterHotKey(Handle,1); Native.UnregisterHotKey(Handle,2); DestroyHandle(); }
}

static class Theme
{
    public static readonly Color Back=Color.FromArgb(24,26,32), Button=Color.FromArgb(38,41,50), Hover=Color.FromArgb(58,86,158),
        Text=Color.FromArgb(236,239,247), Muted=Color.FromArgb(140,148,168), Border=Color.FromArgb(56,60,72);
}

sealed class Palette : Form
{
    public Action<int> Chosen;
    public Action Settings;
    readonly Label hint;
    public Palette()
    {
        SuspendLayout();
        AutoScaleDimensions=new SizeF(96F,96F); AutoScaleMode=AutoScaleMode.Dpi;
        Text="VDM Text"; FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
        BackColor=Theme.Back; ClientSize=new Size(362,68); StartPosition=FormStartPosition.Manual;
        Font=new Font("Segoe UI",10F);
        string[] labels={"RU ↔ EN","AA","aa","Aa"};
        string[] tips={"Исправить раскладку: ghbdtn → привет","ВЕРХНИЙ РЕГИСТР","нижний регистр","Как в предложении: первая буква заглавная"};
        ToolTip tooltip=new ToolTip {InitialDelay=300};
        int[] widths={86,54,54,54};
        int x=8;
        for(int i=0;i<4;i++)
        {
            int action=i;
            Button b=Flat(labels[i],new Point(x,8),new Size(widths[i],38),Theme.Text,Theme.Button);
            b.Click+=(s,e)=>{if(Chosen!=null) Chosen(action);}; tooltip.SetToolTip(b,tips[i]); Controls.Add(b);
            x+=widths[i]+5;
        }
        Button settings=Flat("⚙",new Point(274,8),new Size(38,38),Theme.Muted,Theme.Back);
        settings.Click+=(s,e)=>{if(Settings!=null)Settings();};Controls.Add(settings);tooltip.SetToolTip(settings,"Настройки (Alt+Shift+X)");
        Button close=Flat("×",new Point(316,8),new Size(38,38),Theme.Muted,Theme.Back);
        close.Click+=(s,e)=>Hide();Controls.Add(close);tooltip.SetToolTip(close,"Закрыть (Esc)");
        hint=new Label {AutoSize=true,ForeColor=Theme.Muted,Location=new Point(10,49),Font=new Font("Segoe UI",8F)};
        Controls.Add(hint);
        UpdateHint();
        ResumeLayout(false);
    }
    static Button Flat(string text,Point at,Size size,Color fore,Color back)
    {
        Button b=new Button {Text=text,Location=at,Size=size,FlatStyle=FlatStyle.Flat,ForeColor=fore,BackColor=back,TabStop=false,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0; b.FlatAppearance.MouseOverBackColor=Theme.Hover; b.FlatAppearance.MouseDownBackColor=Theme.Hover;
        return b;
    }
    public void UpdateHint() { hint.Text="Esc или "+Config.HotkeyName+" — закрыть  ·  Ctrl+Z — отменить замену"; }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.RoundCorners(Handle); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using(Pen pen=new Pen(Theme.Border))e.Graphics.DrawRectangle(pen,0,0,ClientSize.Width-1,ClientSize.Height-1);
    }
    protected override bool ShowWithoutActivation { get {return true;} }
    protected override CreateParams CreateParams {get {var cp=base.CreateParams;cp.ExStyle|=0x08000000|0x80;return cp;}} // no activate, tool window
    protected override void WndProc(ref Message m) {if(m.Msg==0x21){m.Result=(IntPtr)3;return;} base.WndProc(ref m);} // click without taking focus
    public void OpenAt(Point point)
    {
        Rectangle area=Screen.FromPoint(point).WorkingArea;
        Location=new Point(Math.Max(area.Left,Math.Min(point.X-Width/2,area.Right-Width)), Math.Max(area.Top,Math.Min(point.Y-Height-15,area.Bottom-Height)));
        Show();
    }
}

sealed class TextApp : ApplicationContext
{
    public const string Repo="https://github.com/pricklyvdm/vdm-text";
    HotkeyWindow hotkey=new HotkeyWindow();
    Palette palette=new Palette();
    Form settingsWindow;
    System.Windows.Forms.Timer monitor=new System.Windows.Forms.Timer();
    System.Windows.Forms.Timer hotkeyRetry=new System.Windows.Forms.Timer();
    bool mainHotkeyRegistered;
    bool settingsHotkeyRegistered;
    bool hotkeyFailureLogged;
    IntPtr target;
    string selection;
    bool busy;
    DateTime opened;
    RegisteredWaitHandle showWait;
    public TextApp(EventWaitHandle showSignal)
    {
        IntPtr created=palette.Handle; // create the handle now so BeginInvoke works from other threads
        hotkey.Pressed=async ()=>await Open();
        hotkey.Settings=ShowSettings;palette.Settings=ShowSettings;
        palette.Chosen=async action=>await Transform(action,Config.Preview);
        monitor.Interval=120;
        monitor.Tick+=(s,e)=>{if(palette.Visible && (Native.GetAsyncKeyState(27)<0 || (Native.GetForegroundWindow()!=target && Native.GetForegroundWindow()!=palette.Handle) || (DateTime.UtcNow-opened).TotalSeconds>20))palette.Hide();};
        palette.VisibleChanged+=(s,e)=>{if(palette.Visible)monitor.Start();else monitor.Stop();};
        hotkeyRetry.Interval=5000;
        hotkeyRetry.Tick+=(s,e)=>EnsureHotkeys();
        // Launching the exe a second time opens settings of the running copy instead of starting a new one.
        showWait=ThreadPool.RegisterWaitForSingleObject(showSignal,(state,timeout)=>{try {palette.BeginInvoke((Action)ShowSettings);} catch {}},null,-1,false);
        EnsureHotkeys();
        if(Config.FirstRun)
        {
            Config.Save();
            try {AutoStart.Set(true);} catch {}
            palette.BeginInvoke((Action)(()=>ShowSettings(true)));
        }
    }
    void EnsureHotkeys()
    {
        if(!mainHotkeyRegistered)mainHotkeyRegistered=Native.RegisterHotKey(hotkey.Handle,1,Config.HotkeyMods[Config.Hotkey],Config.HotkeyKeys[Config.Hotkey]);
        if(!settingsHotkeyRegistered)settingsHotkeyRegistered=Native.RegisterHotKey(hotkey.Handle,2,Config.SettingsMods,Config.SettingsKey);
        if(mainHotkeyRegistered && settingsHotkeyRegistered){hotkeyRetry.Stop();return;}
        if(!hotkeyFailureLogged)
        {
            hotkeyFailureLogged=true;
            Log("Горячая клавиша занята другой программой; повтор каждые 5 секунд.");
        }
        hotkeyRetry.Start();
    }
    bool ChangeHotkey(int index)
    {
        if(index==Config.Hotkey && mainHotkeyRegistered)return true;
        Native.UnregisterHotKey(hotkey.Handle,1);
        if(Native.RegisterHotKey(hotkey.Handle,1,Config.HotkeyMods[index],Config.HotkeyKeys[index]))
        {
            Config.Hotkey=index;mainHotkeyRegistered=true;Config.Save();palette.UpdateHint();return true;
        }
        mainHotkeyRegistered=Native.RegisterHotKey(hotkey.Handle,1,Config.HotkeyMods[Config.Hotkey],Config.HotkeyKeys[Config.Hotkey]);
        return false;
    }
    void Notice(string text) {MessageBox.Show(text,"VDM Text",MessageBoxButtons.OK,MessageBoxIcon.Information);}
    void ShowSettings() {ShowSettings(false);}
    void ShowSettings(bool welcome)
    {
        palette.Hide();
        if(settingsWindow!=null && !settingsWindow.IsDisposed){settingsWindow.Activate();return;}
        Form f=new Form();
        f.SuspendLayout();
        f.AutoScaleDimensions=new SizeF(96F,96F); f.AutoScaleMode=AutoScaleMode.Dpi;
        f.Text=welcome?"VDM Text запущен":"VDM Text — настройки"; f.Font=new Font("Segoe UI",9.5F);
        f.ClientSize=new Size(440,welcome?318:290); f.FormBorderStyle=FormBorderStyle.FixedDialog; f.MaximizeBox=false; f.MinimizeBox=false;
        f.StartPosition=FormStartPosition.CenterScreen; f.ShowIcon=false;
        int y=16;
        if(welcome)
        {
            f.Controls.Add(new Label {Text="Программа работает в фоне, значка в трее нет.\nЭто окно: Alt+Shift+X или запусти файл ещё раз.",Location=new Point(18,y),AutoSize=true,ForeColor=Color.FromArgb(40,100,60)});
            y+=46;
        }
        Label how=new Label {Location=new Point(18,y),AutoSize=true};
        Action updateHow=()=>{how.Text="Выдели текст → "+Config.HotkeyName+" → выбери действие.\nОтменить замену: Ctrl+Z.";};
        updateHow();
        f.Controls.Add(how); y+=48;
        f.Controls.Add(new Label {Text="Горячая клавиша:",Location=new Point(18,y+4),AutoSize=true});
        ComboBox keys=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Location=new Point(150,y),Size=new Size(150,26)};
        keys.Items.AddRange(Config.HotkeyNames); keys.SelectedIndex=Config.Hotkey;
        keys.SelectedIndexChanged+=(s,e)=>
        {
            if(keys.SelectedIndex==Config.Hotkey)return;
            if(ChangeHotkey(keys.SelectedIndex))updateHow();
            else {Notice(Config.HotkeyNames[keys.SelectedIndex]+" уже занята другой программой. Выбери другую.");keys.SelectedIndex=Config.Hotkey;}
        };
        f.Controls.Add(keys); y+=40;
        CheckBox autostart=new CheckBox {Text="Запускать вместе с Windows",Checked=AutoStart.Enabled,Location=new Point(18,y),AutoSize=true};
        autostart.CheckedChanged+=(s,e)=>{try {AutoStart.Set(autostart.Checked);} catch(Exception ex){Notice("Не удалось изменить автозапуск: "+ex.Message);}};
        f.Controls.Add(autostart); y+=30;
        CheckBox preview=new CheckBox {Text="Показывать результат в окне, а не вставлять",Checked=Config.Preview,Location=new Point(18,y),AutoSize=true};
        preview.CheckedChanged+=(s,e)=>{Config.Preview=preview.Checked;Config.Save();};
        f.Controls.Add(preview); y+=36;
        f.Controls.Add(new Label {Text="Работает локально, текст никуда не отправляется.",Location=new Point(18,y),AutoSize=true,ForeColor=Color.DimGray});
        y+=22;
        LinkLabel link=new LinkLabel {Text="v1.0 · исходный код на GitHub",Location=new Point(18,y),AutoSize=true};
        link.LinkClicked+=(s,e)=>{try {Process.Start(Repo);} catch {}};
        f.Controls.Add(link); y+=36;
        Button exit=new Button {Text="Выйти из программы",Location=new Point(18,y),Size=new Size(190,34)};
        exit.Click+=(s,e)=>{f.Close();ExitThread();};
        f.Controls.Add(exit);
        Button done=new Button {Text="Готово",Location=new Point(302,y),Size=new Size(120,34)};
        done.Click+=(s,e)=>f.Close();
        f.Controls.Add(done); f.AcceptButton=done; f.CancelButton=done;
        f.ResumeLayout(false);
        settingsWindow=f;
        f.Show();f.Activate();
    }
    // Only the app name and error text go to the log, never the selected text or clipboard contents.
    public static void Log(string text)
    {
        try
        {
            string path=Path.Combine(Config.Dir,"error.log");
            if(File.Exists(path) && new FileInfo(path).Length>200000)File.Delete(path);
            File.AppendAllText(path,DateTime.Now.ToString("s")+" "+text+Environment.NewLine);
        }
        catch {}
    }
    void Fail(string message,Exception ex)
    {
        bool elevated; string app=target==IntPtr.Zero?"?":Native.Describe(target,out elevated);
        Log(app+": "+(ex==null?message:ex.GetType().Name+": "+ex.Message));
        Notice(message);
    }
    sealed class UserError : Exception { public UserError(string m):base(m){} }
    async Task WaitKeys()
    {
        for(int i=0;i<150 && Native.ModifiersDown();i++)await Task.Delay(20);
        if(Native.ModifiersDown())throw new UserError("Отпусти Ctrl / Alt / Shift и попробуй снова.");
    }
    // The clipboard is often locked for a moment by messengers, browsers or clipboard managers: retry instead of failing.
    static T Retry<T>(Func<T> action)
    {
        for(int i=0;;i++)
        {
            try {return action();}
            catch(ExternalException) {if(i>=12)throw;}
            Thread.Sleep(40);
        }
    }
    // Snapshot the old clipboard into memory (not a live reference that dies once the clipboard changes).
    // Nothing is logged or written to disk.
    static DataObject SaveClipboard()
    {
        try
        {
            IDataObject live=Retry(()=>Clipboard.GetDataObject());
            if(live==null)return null;
            DataObject copy=new DataObject();
            foreach(string format in live.GetFormats(false))
            {
                try {object data=live.GetData(format,false);if(data!=null)copy.SetData(format,false,data);} catch {}
            }
            return copy.GetFormats(false).Length>0?copy:null;
        }
        catch {return null;}
    }
    static void Restore(DataObject previous,uint expected)
    {
        if(Native.GetClipboardSequenceNumber()!=expected)return;
        try { if(previous!=null) Retry(()=>{Clipboard.SetDataObject(previous,true,5,50);return true;}); else Retry(()=>{Clipboard.Clear();return true;}); } catch { }
    }
    async Task<string> CopySelection()
    {
        await WaitKeys();
        if(Native.GetForegroundWindow()!=target)throw new UserError("Активное окно изменилось. Выдели текст заново.");
        DataObject previous=SaveClipboard();
        uint before=Native.GetClipboardSequenceNumber();
        if(!Native.Chord(0x43))throw new UserError("Приложение не разрешило копирование.");
        for(int i=0;i<80;i++)
        {
            await Task.Delay(25);
            if(Native.GetClipboardSequenceNumber()!=before)
            {
                string text=null;
                try
                {
                    // Some apps announce the copy before the text is readable: give it a few short tries.
                    for(int k=0;k<8 && string.IsNullOrEmpty(text);k++)
                    {
                        if(k>0)await Task.Delay(30);
                        text=Retry(()=>Clipboard.ContainsText()?Clipboard.GetText():null);
                    }
                }
                finally {Restore(previous,Native.GetClipboardSequenceNumber());}
                if(string.IsNullOrEmpty(text))throw new UserError("Сначала выдели текст.");
                return text;
            }
        }
        bool elevated; Native.Describe(target,out elevated);
        if(elevated && !Native.SelfElevated())throw new UserError("Это окно запущено от администратора, а VDM Text — с обычными правами. Windows не даёт копировать из такого окна.");
        throw new UserError("Не удалось скопировать выделение. Выдели текст в обычном поле и повтори.");
    }
    async Task Open()
    {
        // Must run before the first await, while Alt is still held.
        if(Native.GetAsyncKeyState(0x12)<0)Native.MaskAltMenu();
        if(busy)return;
        if(palette.Visible){palette.Hide();return;}
        busy=true;target=Native.GetForegroundWindow();Point position=Cursor.Position;
        try { selection=await CopySelection(); if(Native.GetForegroundWindow()!=target)return; opened=DateTime.UtcNow;palette.OpenAt(position); }
        catch(UserError ex){Fail(ex.Message,null);}
        catch(Exception ex){Fail("Не получилось: "+ex.Message,ex);}
        finally{busy=false;}
    }
    async Task Transform(int action,bool preview)
    {
        if(busy || selection==null)return;busy=true;palette.Hide();
        try
        {
            // The palette never takes focus, so the selection copied on the hotkey is still the one in the window: no second Ctrl+C.
            string result=TextRules.Apply(selection,action);
            if(preview){ResultWindow(result);return;}
            if(result==selection)return;
            await WaitKeys();
            if(Native.GetForegroundWindow()!=target)throw new UserError("Окно изменилось: вставка отменена.");
            DataObject previous=SaveClipboard();
            Retry(()=>{Clipboard.SetDataObject(result,true,5,50);return true;});
            uint sequence=Native.GetClipboardSequenceNumber();
            try {if(!Native.Chord(0x56))throw new UserError("Не получилось вставить текст. Проверь права исходного приложения.");await Task.Delay(900);}
            finally{Restore(previous,sequence);}
        }
        catch(UserError ex){Fail(ex.Message,null);}
        catch(Exception ex){Fail("Не получилось: "+ex.Message,ex);}
        finally{busy=false;selection=null;}
    }
    void ResultWindow(string text)
    {
        Form f=new Form {Text="VDM Text — результат",Size=new Size(620,340),StartPosition=FormStartPosition.CenterScreen,TopMost=true,ShowIcon=false};
        TextBox box=new TextBox {Multiline=true,Text=text,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Both,Font=new Font("Segoe UI",12)};
        Button copy=new Button {Text="Скопировать всё",Dock=DockStyle.Bottom,Height=40};copy.Click+=(s,e)=>Clipboard.SetText(box.Text);
        f.Controls.Add(box);f.Controls.Add(copy);f.Show();
    }
    protected override void ExitThreadCore()
    {
        if(showWait!=null)showWait.Unregister(null);
        monitor.Stop();monitor.Dispose();hotkeyRetry.Stop();hotkeyRetry.Dispose();palette.Dispose();
        if(settingsWindow!=null)settingsWindow.Dispose();
        hotkey.Dispose();base.ExitThreadCore();
    }
}

static class Program
{
    static int SelfTest()
    {
        string[,] cases={{"ghbdtn rfr ltkf","привет как дела"},{"привет как дела","ghbdtn rfr ltkf"},{"Ghbdtn","Привет"},{"123 ghbdtn","123 привет"},{"Ghbdtn? Rfr ltkf","Привет, Как дела"}};
        for(int i=0;i<cases.GetLength(0);i++)if(TextRules.Layout(cases[i,0])!=cases[i,1])return 10+i;
        if(TextRules.Sentence("ПРИВЕТ! КАК ДЕЛА?")!="Привет! Как дела?")return 2;
        if(TextRules.Apply("ёжик Test",1)!="ЁЖИК TEST" || TextRules.Apply("ЁЖИК TEST",2)!="ёжик test")return 3;
        return 0;
    }
    [STAThread] static int Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--self-test")return SelfTest();
        bool created;
        using(EventWaitHandle showSignal=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\VDM.Text.Public.Show"))
        using(Mutex single=new Mutex(true,"Local\\VDM.Text.Public",out created))
        {
            if(!created){showSignal.Set();return 0;}
            Config.Load();
            AutoStart.Refresh();
            Native.SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            // Any unexpected error goes to error.log instead of the standard WinForms crash dialog.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException+=(s,e)=>TextApp.Log("Unhandled: "+e.Exception);
            try {Application.Run(new TextApp(showSignal));}catch(InvalidOperationException){}
        }
        return 0;
    }
}
