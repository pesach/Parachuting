# Run with Windows PowerShell 5.1 -STA and an extracted build. No input is dispatched.
param([Parameter(Mandatory)][string]$App,[switch]$CheckCodex)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName System.Speech
$exe = (Resolve-Path -LiteralPath (Join-Path $App 'Parachuting.exe')).Path
$asm = [Reflection.Assembly]::LoadFile($exe)
$panel = [Windows.Markup.XamlReader]::Load($asm.GetManifestResourceStream('Panel.xaml'))
try {
    foreach ($name in 'Target','Provider','Limit','Device','SpeechEngine','ProgressChoices','Models','TourWindow','ScheduleInterval') {
        $box = $panel.FindName($name)
        if (!$box -or !$box.ApplyTemplate()) { throw ('Missing dropdown template for ' + $name) }
        $popup = $box.Template.FindName('PART_Popup',$box)
        $toggle = $box.Template.FindName('Toggle',$box)
        [void]$toggle.ApplyTemplate()
        $edge = $toggle.Template.FindName('B',$toggle)
        if ($edge.CornerRadius.TopLeft -ne $popup.Child.CornerRadius.TopLeft) { throw ('Field and popup corners differ on ' + $name) }
        if ($popup.Child.CornerRadius.TopLeft -lt 7) { throw ('Square list on ' + $name) }
    }
    foreach ($name in 'Remote','Dark','Shortcut','Hands') {
        $box = $panel.FindName($name)
        [void]$box.ApplyTemplate()
        $edge = $box.Template.FindName('CheckEdge',$box)
        if ($edge.CornerRadius.TopLeft -lt 4) { throw ('Square checkbox on ' + $name) }
        $box.IsChecked = $true
        if (!$box.Template.FindName('Tick',$box) -or $box.Template.FindName('Tick',$box).Visibility -ne 'Visible') { throw ('Missing check on ' + $name) }
        $box.IsChecked = $false
        if ($box.Template.FindName('Tick',$box).Visibility -ne 'Collapsed') { throw ('Stale check on ' + $name) }
    }
    if ($panel.FindName('Welcome').Visibility -ne 'Collapsed') { throw 'Inactive setup must be hidden' }
    foreach ($name in 'ChooseOpenAI','ChooseClaude','ChooseGemini','OpenProviderSite','GuideApiKey','GuideSaveKey','GuideRemoveKey','UseProvider','TourRead','SetupHelp','ApiKeySection','SettingsApiKey','SettingsSaveKey','SettingsRemoveKey','QueueBar','ClearQueue','QueueList','ChoiceButtons','HistoryBtn','HistoryPanel','HistoryList','ClearHistory','AddSchedule','ScheduleList','CheckUpdates','UpdateBanner','InstallUpdate','UninstallApp') {
        if (!$panel.FindName($name)) { throw ('Missing setup control ' + $name) }
    }
    $testCred = 'PARACHUTING_TEST_KEY_' + [Guid]::NewGuid().ToString('N').Substring(0,8)
    try {
        [Credentials]::Save($testCred, 'test-secret-value')
        if ([Credentials]::Read($testCred) -ne 'test-secret-value') { throw 'Credential round-trip failed' }
        if ([Credentials]::Source($testCred) -ne 'credential') { throw 'Credential source mismatch' }
        [void][Credentials]::Delete($testCred)
        if ($null -ne [Credentials]::Read($testCred)) { throw 'Credential delete failed' }
    } finally { [void][Credentials]::Delete($testCred) }
    $mode = $panel.FindName('Modes')
    if ($mode.Children.Count -ne 3) { throw 'Mode selection missing' }
    $path = Join-Path $PSScriptRoot '..\assets\desktop.png'
    $light = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $path).Path))
    $path = Join-Path $PSScriptRoot '..\assets\desktop-dark.png'
    $dark = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $path).Path))
    if (![Desktop]::Matches($light,$light,667,51,$true)) { throw 'Identical frame refused' }
    if ([Desktop]::Matches($light,$dark,667,51,$true)) { throw 'Different target appearance accepted' }
    if ([Desktop]::Matches($light,$dark,0,0,$false)) { throw 'Changed frame accepted for keys' }
    $flags = [Reflection.BindingFlags]'NonPublic,Static'
    $keyStroke = [Desktop].GetMethod('KeyStroke',$flags)
    if ($keyStroke.Invoke($null,@('control+a')).Length -ne 4) { throw 'control+a should be allowed' }
    foreach ($blocked in 'control+tab','alt+f4','shift+enter') {
        $rejected = $false
        try { [void]$keyStroke.Invoke($null,@($blocked)) } catch { $rejected = $true }
        if (!$rejected) { throw ('Blocked shortcut accepted: ' + $blocked) }
    }
    $programType = $asm.GetType('Program')
    $safeReview = $programType.GetMethod('SafeReviewText',$flags)
    if (!$safeReview.Invoke($null,@("Click Save`r`nNext"))) { throw 'Normal review text rejected' }
    foreach ($bad in '',"Click`0Save",("Click " + [char]0x202E + "Save"),("Click " + [char]0x200B + "Save"),("Click " + [char]::ConvertFromUtf32(0xE0001) + "Save"),('a' * 2001)) {
        if ($safeReview.Invoke($null,@($bad))) { throw 'Unsafe review text accepted' }
    }
    $validModel = $programType.GetMethod('ValidModel',$flags)
    if (!$validModel.Invoke($null,@('gpt-4.1-mini'))) { throw 'Valid model rejected' }
    if ($validModel.Invoke($null,@('bad model name!'))) { throw 'Invalid model accepted' }
    $parseModels = $programType.GetMethod('ParseDiscoveredModels',$flags)
    $ollamaList = $parseModels.Invoke($null,@('{"models":[{"name":"qwen2.5vl:7b"},{"name":"bad model!"}]}',$true))
    if ($ollamaList.Count -ne 1 -or $ollamaList[0] -ne 'qwen2.5vl:7b') { throw 'Ollama model parsing failed' }
    $lmList = $parseModels.Invoke($null,@('{"data":[{"id":"llava-1.6"}]}',$false))
    if ($lmList.Count -ne 1 -or $lmList[0] -ne 'llava-1.6') { throw 'LM Studio model parsing failed' }
    $isLocal = $programType.GetMethod('IsLocalProvider',$flags)
    foreach ($p in 'LMStudio','Ollama','vLLM','Local server') {
        if (!$isLocal.Invoke($null,@($p))) { throw ('Local provider not recognized: ' + $p) }
    }
    if ($isLocal.Invoke($null,@('OpenAI'))) { throw 'Cloud provider marked as local' }
    $isLoopback = $programType.GetMethod('IsLoopbackEndpoint',$flags)
    if (!$isLoopback.Invoke($null,@('http://localhost:8080/v1'))) { throw 'Loopback localhost rejected' }
    if (!$isLoopback.Invoke($null,@('http://127.0.0.1:8000/v1'))) { throw 'Loopback 127.0.0.1 rejected' }
    if ($isLoopback.Invoke($null,@('https://llm.example.com/v1'))) { throw 'Remote HTTPS marked as loopback' }
    $compareTags = $programType.GetMethod('CompareTags',$flags)
    if ($compareTags.Invoke($null,@('v0.1.0-preview.9','v0.1.0-preview.10')) -ge 0) { throw 'Preview tag ordering failed' }
    if ($compareTags.Invoke($null,@('v0.1.0-preview.10','v0.1.0')) -ge 0) { throw 'Stable > preview ordering failed' }
    if ($compareTags.Invoke($null,@('v0.1.0-preview.10','v0.1.0-preview.10')) -ne 0) { throw 'Equal tag comparison failed' }
    $parseChecksum = $programType.GetMethod('ParseChecksum',$flags)
    $fakeHash = 'a' * 64
    if ($parseChecksum.Invoke($null,@(($fakeHash + "  ParachutingSetup.exe`n"),'ParachutingSetup.exe')) -ne $fakeHash) { throw 'SHA256SUMS parse failed' }
    if ($null -ne $parseChecksum.Invoke($null,@('not-a-hash  ParachutingSetup.exe','ParachutingSetup.exe'))) { throw 'Malformed checksum accepted' }
    $nextRun = $programType.GetMethod('ComputeNextRun',$flags)
    $baseTime = [DateTime]::SpecifyKind([DateTime]'2026-12-15T12:00:00Z',[DateTimeKind]::Utc)
    if (($nextRun.Invoke($null,@($baseTime,5)) - $baseTime).TotalMinutes -ne 15) { throw 'Schedule min interval clamp failed' }
    if (($nextRun.Invoke($null,@($baseTime,30)) - $baseTime).TotalMinutes -ne 30) { throw 'Schedule 30m interval failed' }
    if (($nextRun.Invoke($null,@($baseTime,5000)) - $baseTime).TotalMinutes -ne 1440) { throw 'Schedule max interval clamp failed' }
    $voice = [Voice]::new([Action[string]]{throw 'Unexpected transcription'},[Action[string]]{param($message) Write-Verbose $message})
    try {
        if ($voice.Listening -or $voice.Transcribing) { throw 'Audio started without request' }
        $wav = Join-Path $env:WINDIR 'Media\ding.wav'
        if (Test-Path -LiteralPath $wav) {
            $voice.TranscribeFile($wav)
            if (!$voice.Transcribing) { throw 'WAV transcription failed to start' }
            $voice.Stop()
            if ($voice.Transcribing -or $voice.Listening) { throw 'Stop did not cancel WAV' }
            'Local WAV start and cancellation passed'
        } else { Write-Warning 'Windows ding.wav missing. WAV lifecycle skipped.' }
    } finally { $voice.Dispose() }
    'Dropdown, mode, frame and idle speech checks passed'
} finally { $panel.Close() }


# Opt-in live check sends only the project's published light panel to Codex.
if (!$CheckCodex) {return}
Add-Type -AssemblyName System.Web.Extensions
$plannerType=$asm.GetType('Program').GetNestedType('Planner',[Reflection.BindingFlags]::NonPublic)
$planner=[Activator]::CreateInstance($plannerType,$true)
$cancel=[Threading.CancellationTokenSource]::new(120000)
try {
    $inputData=[Collections.Generic.Dictionary[string,object]]::new()
    $inputData.Add('spec','codex:default')
    $inputData.Add('jpeg',$light)
    $inputData.Add('mode','Preview')
    $inputData.Add('controls','')
    $inputData.Add('history',[string[]]@())
    $inputData.Add('request','Which mode is selected?')
    $first=$planner.Think($inputData,$cancel.Token,$true).GetAwaiter().GetResult()
    if ($first.op -ne 'done' -or $first.text -notmatch 'Preview') { throw ('Unexpected response '+$first.error) }
    $inputData['request']='Click the settings gear.'
    $next=$planner.Think($inputData,$cancel.Token,$true).GetAwaiter().GetResult()
    if ($next.op -ne 'click' -or [Math]::Abs($next.x-667) -gt 20 -or [Math]::Abs($next.y-51) -gt 20) {throw ('Unexpected target '+$next.error)}
    'C# worker round trip verified at '+$next.x+','+$next.y
} finally {
    $planner.Dispose()
    $cancel.Dispose()
}
