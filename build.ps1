# Dong goi app C# vao thu muc dist (kem san .NET, may khac khong can cai gi)
# Thu muc dist\data (cau hinh) duoc giu nguyen
param([string]$Out = "$PSScriptRoot\dist")
$running = Get-Process AutoReportMail -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$Out\AutoReportMail.exe" }
if ($running) { Write-Host "Hay thoat app (chuot phai bieu tuong canh dong ho > Thoat) roi chay lai."; exit 1 }
dotnet publish "$PSScriptRoot\src" -c Release --self-contained -o $Out -p:DebugType=none
exit $LASTEXITCODE
