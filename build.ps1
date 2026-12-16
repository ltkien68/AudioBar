$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wm = "$env:WINDIR\System32\WinMetadata"   # API media của Windows (đọc ảnh bìa)
$rt = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll"
& "$fw\csc.exe" /nologo /target:winexe /out:"$PSScriptRoot\AudioBars.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    /r:"$wm\Windows.Media.winmd" /r:"$wm\Windows.Foundation.winmd" /r:"$wm\Windows.Storage.winmd" `
    /r:"$rt" "$PSScriptRoot\AudioBars.cs"
exit $LASTEXITCODE
