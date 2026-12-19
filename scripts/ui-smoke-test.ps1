[CmdletBinding()]
param(
    [string]$Exe = '',
    [string]$SamplesDir = '',
    [string]$OutputDir = '',
    [int]$WaitSeconds = 30
)

$ErrorActionPreference = 'Stop'

if (-not $Exe) { $Exe = Join-Path $PSScriptRoot '..\src\CircuitSim.App\bin\Debug\net10.0-windows\CircuitSim.App.exe' }
if (-not $SamplesDir) { $SamplesDir = Join-Path $PSScriptRoot '..\samples' }
if (-not $OutputDir) { $OutputDir = Join-Path $PSScriptRoot '..\artifacts\screenshots' }

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

if (-not ('UiSmokeNative' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class UiSmokeNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    public static void DoubleClick(int x, int y) {
        SetCursorPos(x, y); System.Threading.Thread.Sleep(120);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(90);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }
    public static void MouseWheel(int x, int y, int delta) {
        SetCursorPos(x, y); System.Threading.Thread.Sleep(120);
        mouse_event(0x0800, 0, 0, unchecked((uint)delta), UIntPtr.Zero);
    }
}
"@
}

$Exe = [System.IO.Path]::GetFullPath($Exe)
$SamplesDir = [System.IO.Path]::GetFullPath($SamplesDir)
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
if (-not (Test-Path $Exe)) { throw "找不到可执行文件：$Exe（请先执行 dotnet build）" }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

function Find-ById($Window, [string]$Id) {
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    return $Window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Start-App([string]$SamplePath) {
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $Exe
    $startInfo.Arguments = '"' + $SamplePath + '"'
    $startInfo.UseShellExecute = $false
    $startInfo.WorkingDirectory = Split-Path -Parent $Exe
    $process = [System.Diagnostics.Process]::Start($startInfo)
    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $window = $null
    while ((Get-Date) -lt $deadline) {
        $process.Refresh()
        if ($process.HasExited) { throw "应用提前退出，退出码 $($process.ExitCode)" }
        $condition = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
        $window = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Children, $condition)
        if ($window -and ($window.Current.Name -like 'CircuitSim*')) { break }
        Start-Sleep -Milliseconds 300
    }
    if (-not $window) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        throw '等待应用主窗口超时。'
    }
    return [pscustomobject]@{ Process = $process; Window = $window }
}

function Wait-Status($Window, [string]$Text, [int]$TimeoutSeconds = 30) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $status = Find-ById $Window 'StatusText'
        if ($status) {
            $name = $status.Current.Name
            if ($name -like "*$Text*") { return $name }
            if ($name -like '*仿真失败*') { throw "仿真失败：$name" }
            if ($name -like '*已取消*') { throw "仿真已取消：$name" }
        }
        Start-Sleep -Milliseconds 200
    }
    $current = '(状态栏不存在)'
    $status = Find-ById $Window 'StatusText'
    if ($status) { $current = $status.Current.Name }
    throw "等待状态 [$Text] 超时，当前状态：$current"
}

function Invoke-Button($Window, [string]$Id) {
    $button = Find-ById $Window $Id
    if (-not $button) { throw "找不到按钮：$Id" }
    $pattern = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
}

function Select-ComboItem($Window, [string]$ComboId, [string]$ItemName) {
    $combo = Find-ById $Window $ComboId
    if (-not $combo) { throw "找不到下拉框：$ComboId" }
    $expand = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    Start-Sleep -Milliseconds 300
    $item = $null
    $itemCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $ItemName)
    $item = $combo.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $itemCondition)
    if (-not $item) {
        $root = [System.Windows.Automation.AutomationElement]::RootElement
        $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCondition)
        foreach ($candidate in $all) {
            if ($candidate.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem') { $item = $candidate; break }
        }
    }
    if (-not $item) {
        $expand.Collapse()
        throw "找不到下拉项：$ItemName"
    }
    $selection = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
    $expand.Collapse()
    Start-Sleep -Milliseconds 200
}

function Ensure-Checked($Window, [string]$Id) {
    $check = Find-ById $Window $Id
    if (-not $check) { throw "找不到复选框：$Id" }
    $toggle = $check.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) { $toggle.Toggle() }
}

function Set-Text($Window, [string]$Id, [string]$Value) {
    $box = Find-ById $Window $Id
    if (-not $box) { throw "找不到文本框：$Id" }
    $pattern = $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $pattern.SetValue($Value)
}

function Capture-WindowHandle([IntPtr]$Handle, [string]$Path) {
    [UiSmokeNative]::SetForegroundWindow($Handle) | Out-Null
    Start-Sleep -Milliseconds 500
    $rect = New-Object UiSmokeNative+RECT
    [UiSmokeNative]::GetWindowRect($Handle, [ref]$rect) | Out-Null
    $width = $rect.Right - $rect.Left
    $height = $rect.Bottom - $rect.Top
    $bitmap = New-Object System.Drawing.Bitmap $width, $height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size $width, $height))
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bitmap.Dispose()
}

function Capture-Window($Process, [string]$Path) {
    $Process.Refresh()
    Capture-WindowHandle $Process.MainWindowHandle $Path
}

function Stop-App($App) {
    if ($App -and $App.Process -and -not $App.Process.HasExited) {
        Stop-Process -Id $App.Process.Id -Force -ErrorAction SilentlyContinue
    }
}

function Get-PidCondition($App) {
    return New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $App.Process.Id)
}

function Wait-WindowByTitle($App, [string]$Title, [int]$TimeoutSeconds = 10) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $children = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            (Get-PidCondition $App))
        foreach ($child in $children) {
            if ($child.Current.ControlType.ProgrammaticName -eq 'ControlType.Window' -and
                $child.Current.Name -like "$Title*") { return $child }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "等待窗口 [$Title] 超时。"
}

function Close-AutomationWindow($Window) {
    try {
        $pattern = $Window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        $pattern.Close()
        Start-Sleep -Milliseconds 300
    }
    catch {
        # 窗口可能已经关闭。
    }
}

function Get-CanvasInfo($App) {
    $canvas = Find-ById $App.Window 'Schematic'
    if (-not $canvas) { throw '找不到画布自动化元素。' }
    $rect = $canvas.Current.BoundingRectangle
    $App.Process.Refresh()
    $handle = $App.Process.MainWindowHandle
    $dpi = [UiSmokeNative]::GetDpiForWindow($handle)
    $scale = $dpi / 96.0
    return [pscustomobject]@{
        CenterX = $rect.Left + $rect.Width / 2.0
        CenterY = $rect.Top + $rect.Height / 2.0
        Scale = $scale
    }
}

function Get-WorldScreenPoint($App, [double]$WorldX, [double]$WorldY) {
    $canvas = Get-CanvasInfo $App
    $x = [int]([Math]::Round($canvas.CenterX + ($WorldX - 500) * $canvas.Scale))
    $y = [int]([Math]::Round($canvas.CenterY + ($WorldY - 250) * $canvas.Scale))
    return @($x, $y)
}

function Get-AutomationNames($Window) {
    $all = $Window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    return @($all | ForEach-Object { $_.Current.Name })
}

function Test-GeneralSimulation {
    $app = Start-App (Join-Path $SamplesDir 'voltage-divider.circ.json')
    try {
        Wait-Status $app.Window '已打开' | Out-Null
        $canvas = Find-ById $app.Window 'Schematic'
        if (-not $canvas) { throw '未找到画布自动化元素。' }
        if (Find-ById $app.Window 'NodeVoltageList') { throw '下方节点电压结果区仍然存在。' }
        Invoke-Button $app.Window 'RunButton'
        $status = Wait-Status $app.Window '一般仿真完成'
        Start-Sleep -Milliseconds 400
        Capture-Window $app.Process (Join-Path $OutputDir 'ui-general-simulation.png')
        Write-Host "[OK] 一般仿真：$status"
    }
    finally {
        Stop-App $app
    }
}

function Test-ConnectionPointSample {
    $app = Start-App (Join-Path $SamplesDir 'connection-points.circ.json')
    try {
        Wait-Status $app.Window '已打开' | Out-Null
        Invoke-Button $app.Window 'RunButton'
        $status = Wait-Status $app.Window '一般仿真完成'
        Start-Sleep -Milliseconds 400
        Capture-Window $app.Process (Join-Path $OutputDir 'ui-connection-points.png')
        Write-Host "[OK] 连接点示例：$status"
    }
    finally {
        Stop-App $app
    }
}

function Test-ProbeGeneralWindows {
    $app = Start-App (Join-Path $SamplesDir 'probe-demo.circ.json')
    try {
        Wait-Status $app.Window '已打开' | Out-Null
        Invoke-Button $app.Window 'RunButton'
        Wait-Status $app.Window '一般仿真完成' | Out-Null

        $voltagePoint = Get-WorldScreenPoint $app 430 300
        [UiSmokeNative]::SetForegroundWindow($app.Process.MainWindowHandle) | Out-Null
        Start-Sleep -Milliseconds 300
        [UiSmokeNative]::DoubleClick($voltagePoint[0], $voltagePoint[1])
        $voltageWindow = Wait-WindowByTitle $app '电压探针' 8
        $names = Get-AutomationNames $voltageWindow
        if ($names -notcontains '5 V') { throw '一般仿真电压探针窗口中没有找到 5 V。' }
        Capture-WindowHandle ([IntPtr]$voltageWindow.Current.NativeWindowHandle) (Join-Path $OutputDir 'ui-probe-voltage.png')
        Close-AutomationWindow $voltageWindow

        $currentPoint = Get-WorldScreenPoint $app 400 300
        [UiSmokeNative]::SetForegroundWindow($app.Process.MainWindowHandle) | Out-Null
        Start-Sleep -Milliseconds 300
        [UiSmokeNative]::DoubleClick($currentPoint[0], $currentPoint[1])
        $currentWindow = Wait-WindowByTitle $app '电流探针' 8
        $currentNames = Get-AutomationNames $currentWindow
        if ($currentNames -notcontains '0 A') { throw '一般仿真电流探针窗口中没有找到 0 A。' }
        Capture-WindowHandle ([IntPtr]$currentWindow.Current.NativeWindowHandle) (Join-Path $OutputDir 'ui-probe-current.png')
        Write-Host '[OK] 一般仿真探针窗口：电压 5 V，电流 0 A。'
    }
    finally {
        Stop-App $app
    }
}

function Test-ProbeTransientChart {
    $app = Start-App (Join-Path $SamplesDir 'probe-demo.circ.json')
    try {
        Wait-Status $app.Window '已打开' | Out-Null
        Select-ComboItem $app.Window 'AnalysisCombo' '瞬态仿真'
        Ensure-Checked $app.Window 'SkipDcCheck'
        Set-Text $app.Window 'StepBox' '10u'
        Set-Text $app.Window 'StopTimeBox' '5m'
        Invoke-Button $app.Window 'RunButton'
        $status = Wait-Status $app.Window '瞬态仿真完成' 40
        Start-Sleep -Milliseconds 500

        $voltagePoint = Get-WorldScreenPoint $app 430 300
        [UiSmokeNative]::SetForegroundWindow($app.Process.MainWindowHandle) | Out-Null
        Start-Sleep -Milliseconds 300
        [UiSmokeNative]::DoubleClick($voltagePoint[0], $voltagePoint[1])
        $chartWindow = Wait-WindowByTitle $app '电压探针' 8
        Capture-WindowHandle ([IntPtr]$chartWindow.Current.NativeWindowHandle) (Join-Path $OutputDir 'ui-probe-transient.png')
        Write-Host "[OK] 瞬态探针曲线：$status"
    }
    finally {
        Stop-App $app
    }
}

function Test-TransientRequiresProbe {
    $app = Start-App (Join-Path $SamplesDir 'voltage-divider.circ.json')
    try {
        Wait-Status $app.Window '已打开' | Out-Null
        Select-ComboItem $app.Window 'AnalysisCombo' '瞬态仿真'
        Invoke-Button $app.Window 'RunButton'
        $dialog = Wait-WindowByTitle $app '提示' 8
        $names = Get-AutomationNames $dialog
        if (($names -join ' ') -notmatch '探针') { throw '瞬态仿真无探针时未给出探针提示。' }
        $all = $dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        $ok = $null
        foreach ($element in $all) {
            if ($element.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -and
                $element.Current.Name -like '*确定*') { $ok = $element; break }
        }
        if ($ok) {
            $ok.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        }
        Start-Sleep -Milliseconds 300
        Write-Host '[OK] 瞬态仿真无探针时被阻止并提示。'
    }
    finally {
        Stop-App $app
    }
}

function Test-WheelZoom {
    $app = Start-App (Join-Path $SamplesDir 'voltage-divider.circ.json')
    try {
        Wait-Status $app.Window '已打开' | Out-Null
        $before = (Find-ById $app.Window 'ZoomText').Current.Name
        $canvas = Get-CanvasInfo $app
        [UiSmokeNative]::SetForegroundWindow($app.Process.MainWindowHandle) | Out-Null
        Start-Sleep -Milliseconds 300
        [UiSmokeNative]::MouseWheel([int]$canvas.CenterX, [int]$canvas.CenterY, 120)
        Start-Sleep -Milliseconds 500
        $after = (Find-ById $app.Window 'ZoomText').Current.Name
        if ($before -eq $after) { throw "滚轮缩放未改变画布比例：$before -> $after" }
        Capture-Window $app.Process (Join-Path $OutputDir 'ui-wheel-zoom.png')
        Write-Host "[OK] 滚轮缩放：$before -> $after"
    }
    finally {
        Stop-App $app
    }
}

Test-GeneralSimulation
Test-ConnectionPointSample
Test-ProbeGeneralWindows
Test-ProbeTransientChart
Test-TransientRequiresProbe
Test-WheelZoom
Write-Host 'UI 冒烟测试全部通过。'
