# For the tests that use the window: finds things by their spoken names, presses them, and takes pictures.
# Expects $Theme to be set.
$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot\.."
if ($env:GITHUB_ACTIONS -eq 'true') {
    # The runner is discarded afterwards. On any other computer the theme stays as it is.
    Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme ([int]($Theme -ne 'dark'))
    try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null } catch { "Resolution stays: $_" }
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class Shot {
    [DllImport("user32")] static extern bool PrintWindow(IntPtr w, IntPtr dc, uint flags);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr w, out Rect r);
    [DllImport("user32")] static extern bool SetProcessDPIAware();
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32")] static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint what, int size, ref Contrast value, uint tell);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Contrast { public int Size; public uint Flags; public string Scheme; }
    public static bool HighContrast() { var c = new Contrast { Scheme = "High Contrast Black", Flags = 1 }; c.Size = Marshal.SizeOf(c); return SystemParametersInfo(0x43, c.Size, ref c, 2); }
    struct Rect { public int L, T, R, B; }
    delegate bool Each(IntPtr w, IntPtr more);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr w, Each each, IntPtr more);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr w, uint m, IntPtr a, System.Text.StringBuilder b, uint how, uint wait, out IntPtr result);
    static string TextOf(IntPtr w) { var b = new System.Text.StringBuilder(2000); IntPtr r; SendMessageTimeout(w, 0xD, (IntPtr)b.Capacity, b, 2, 1000, out r); return b.ToString().Replace("&", ""); }
    // For windows with classic controls: their text, and the control with a given text.
    public static string[] Texts(IntPtr w) {
        var all = new System.Collections.Generic.List<string>();
        EnumChildWindows(w, delegate(IntPtr c, IntPtr m) { var t = TextOf(c); if (IsWindowVisible(c) && t != "") all.Add(t); return true; }, IntPtr.Zero);
        return all.ToArray();
    }
    public static IntPtr Control(IntPtr w, string text) {
        var found = IntPtr.Zero;
        EnumChildWindows(w, delegate(IntPtr c, IntPtr m) { if (IsWindowVisible(c) && IsWindowEnabled(c) && TextOf(c) == text) { found = c; return false; } return true; }, IntPtr.Zero);
        return found;
    }
    public static void Click(IntPtr c) { PostMessage(c, 0xF5, IntPtr.Zero, IntPtr.Zero); }
    public static void Ready() { SetProcessDPIAware(); }
    public static void Front(IntPtr w) { SetForegroundWindow(w); }
    public static void Close(IntPtr w) { PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero); }
    public static void Save(IntPtr w, string file) {
        Rect r; GetWindowRect(w, out r);
        using (var map = new Bitmap(r.R - r.L, r.B - r.T)) {
            using (var g = Graphics.FromImage(map)) { var dc = g.GetHdc(); PrintWindow(w, dc, 2); g.ReleaseHdc(dc); }
            map.Save(file);
        }
    }
}
'@
[Shot]::Ready()
if ($Theme -eq 'contrast' -and $env:GITHUB_ACTIONS -eq 'true') { "High contrast: $([Shot]::HighContrast())"; Start-Sleep 2 }
$A = [System.Windows.Automation.AutomationElement]
$Tree = [System.Windows.Automation.TreeScope]
$Kinds = [System.Windows.Automation.ControlType]
New-Item -ItemType Directory -Force pictures | Out-Null
$script:wrong = 0; $script:count = 0

function Test-That([string] $what, [bool] $ok) {
    if ($ok) { "  ok     $what" } else { "  WRONG  $what"; $script:wrong++ }
}
function Find-All($in, $kind) {
    $in.FindAll($Tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $kind)))
}
# Waits for something with this name. A name that ends in * is a beginning.
function Find-Named([string] $name, $kind, $in = $script:window, [double] $seconds = 8, [switch] $OrNothing) {
    $until = (Get-Date).AddSeconds($seconds)
    do {
        foreach ($e in (Find-All $in $kind)) { try { if ($e.Current.Name -like $name) { return $e } } catch { } }
        Start-Sleep -Milliseconds 150
    } while ((Get-Date) -lt $until)
    if (-not $OrNothing) { throw "Not found: $name" }
}
function Press($element) {
    $pattern = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $pattern)) { $pattern.Invoke() }
    elseif ($element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref] $pattern)) { $pattern.Toggle() }
    elseif ($element.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $pattern)) { $pattern.Expand() }
    else { throw "Can't be pressed: $($element.Current.Name)" }
    Start-Sleep -Milliseconds 350
}
function Select-Line([string] $name) {
    (Find-Named $name $Kinds::ListItem).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
}
function Save-Picture([string] $name, $of = $script:window) {
    Start-Sleep -Milliseconds 400
    $script:count++
    [Shot]::Save([IntPtr] $of.Current.NativeWindowHandle, "$PWD\pictures\$Theme-$('{0:00}' -f $script:count)-$name.png")
}
function Send-Keys([string] $keys) {
    [System.Windows.Forms.SendKeys]::SendWait($keys)
    Start-Sleep -Milliseconds 400
}
# The same as Find-Named and Press, for windows made of older controls.
function Find-Control([string] $text, $in, [double] $seconds = 8, [switch] $OrNothing) {
    $until = (Get-Date).AddSeconds($seconds)
    do {
        $found = [Shot]::Control([IntPtr] $in.Current.NativeWindowHandle, $text)
        if ($found -ne [IntPtr]::Zero) { return $found }
        Start-Sleep -Milliseconds 150
    } while ((Get-Date) -lt $until)
    if (-not $OrNothing) { throw "Not found: $text" }
}
function Press-Control([string] $text, $in) { [Shot]::Click((Find-Control $text $in)); Start-Sleep -Milliseconds 350 }
function Get-Focused { $A::FocusedElement.Current.Name }
function Get-Window([string] $title, [double] $seconds = 40) {
    $until = (Get-Date).AddSeconds($seconds)
    do {
        $found = $A::RootElement.FindFirst($Tree::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $title)))
        if ($found) { return $found }
        if ($script:app.HasExited) { throw "The app ended with 0x$('{0:X}' -f $script:app.ExitCode)" }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $until)
    throw "No window: $title"
}
function Test-Selected([string] $line) {
    (Find-Named $line $Kinds::ListItem).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
}
