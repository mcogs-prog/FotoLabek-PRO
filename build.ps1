# Budowanie Foto labek PRO v4.0.0 z Krzywymi RGB, Kadrowaniem i Wielojęzycznością (PL/EN/DE/LT)
Write-Host ">>> Kompilacja Foto labek PRO v4.0.0 (.NET 8.0 win-x64)..." -ForegroundColor Cyan
dotnet publish FotoLabek.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true

if ($LASTEXITCODE -eq 0) {
    Write-Host ">>> dotnet publish zakonczony sukcesem!" -ForegroundColor Green
    
    $iscc = (Get-ChildItem -Path "C:\Program Files*", "${env:LOCALAPPDATA}\Programs" -Filter "ISCC.exe" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
    if ($iscc) {
        Write-Host ">>> Budowanie instalatora przez: $iscc" -ForegroundColor Yellow
        & $iscc .\FotoLabek_Setup.iss
        if ($LASTEXITCODE -eq 0) {
            Write-Host ">>> Sukces! Instalator utworzony: .\Output\FotoLabek_PRO_v4.0.0_Setup.exe" -ForegroundColor Green
            explorer.exe .\Output
        }
    } else {
        Write-Host ">>> Otworz plik FotoLabek_Setup.iss w Inno Setup i nacisnij F9." -ForegroundColor Yellow
    }
} else {
    Write-Host ">>> Blad kompilacji dotnet!" -ForegroundColor Red
}
