# Create desktop shortcut for KuaiTie (ASCII only; rename to Chinese afterwards via bash)
$ws = New-Object -ComObject WScript.Shell
$desktop = [Environment]::GetFolderPath('Desktop')
$sc = $ws.CreateShortcut("$desktop\KuaiTie.lnk")
$sc.TargetPath = "E:\KuaiTie\KuaiTie.exe"
$sc.WorkingDirectory = "E:\KuaiTie"
$sc.Description = "KuaiTie clipboard history"
$sc.Save()
Write-Host "DESKTOP=$desktop"
