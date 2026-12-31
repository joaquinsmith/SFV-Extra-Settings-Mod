# Creates the "runtime" folder: official portable Python plus Frida. Nothing is installed on the PC.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
$root = Split-Path -Parent $PSScriptRoot
$runtime = Join-Path $root 'runtime'
if (Test-Path -LiteralPath $runtime) { throw 'The runtime folder already exists. Delete it first if you want to create it again.' }

$files = @(
    @{ Name = 'python.zip'; To = $runtime
       Url = 'https://www.python.org/ftp/python/3.13.17/python-3.13.17-embed-amd64.zip'
       Sha = '9e35319bffedab8b36ad44d8f377cb4f1733bcec257a0b6d04d94f01486ddb38' },
    @{ Name = 'frida.zip'; To = (Join-Path $runtime 'Lib\site-packages')
       Url = 'https://files.pythonhosted.org/packages/0b/9e/ac30db7b9237446cd2fab80323f1d9a505aa33bc44de591a9350e95455a1/frida-17.28.0-cp37-abi3-win_amd64.whl'
       Sha = '00df7c9a3913ec05d317a95e3976e9f5c9ab778c8c30ecc332a1f2c1a9606639' }
)
$temp = Join-Path ([IO.Path]::GetTempPath()) ('sfv_runtime_' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    foreach ($f in $files) {
        $zip = Join-Path $temp $f.Name
        Write-Host "Downloading $($f.Url)"
        Invoke-WebRequest -UseBasicParsing -Uri $f.Url -OutFile $zip
        if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $f.Sha) { throw "Wrong SHA-256: $($f.Url)" }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($f in $files) { [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $temp $f.Name), $f.To) }
    # This file tells the portable Python where to look, and makes it ignore any Python installed on the PC.
    Set-Content -LiteralPath (Join-Path $runtime 'python313._pth') -Encoding Ascii -Value 'python313.zip', '.', 'Lib\site-packages'
}
finally { Remove-Item -LiteralPath $temp -Recurse -Force }
Write-Host 'Done: runtime folder created.'
