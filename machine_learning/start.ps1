# Starts the ML service on http://localhost:8000, the address the web app sends photos to.
# The first time it makes a .venv folder here and installs what main.py needs (a few minutes).
# Run it from a terminal:  .\machine_learning\start.ps1   (leave it running, stop with Ctrl+C)

$here = $PSScriptRoot
$venvPython = Join-Path $here ".venv\Scripts\python.exe"

if (-not (Test-Path $venvPython)) {
    # ultralytics needs a Python that PyTorch supports: 3.12 works, very new versions may not
    $py = $null
    foreach ($v in "3.12", "3.11", "3.13") {
        & py "-$v" -c "pass" 2>$null
        if ($LASTEXITCODE -eq 0) { $py = $v; break }
    }
    if (-not $py) { Write-Error "Install Python 3.12 from python.org first."; exit 1 }
    Write-Host "Making .venv with Python $py and installing packages, this takes a few minutes..."
    & py "-$py" -m venv (Join-Path $here ".venv")
    & $venvPython -m pip install --disable-pip-version-check -r (Join-Path $here "requirements.txt")
    if ($LASTEXITCODE -ne 0) { Write-Error "Installing the packages failed."; exit 1 }
}

Set-Location $here
& $venvPython -m uvicorn main:app --host 127.0.0.1 --port 8000
