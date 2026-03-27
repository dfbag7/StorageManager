$fullPath = Resolve-Path ".\StorageManager.Api.exe"

New-Service -Name "StorageManager" -BinaryPathName "`"$($fullPath.Path)`" --service" -StartupType Automatic

# Finally start the service
Start-Service -Name StorageManager

