param(
    [string]$PythonExe
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$venvRoot = Join-Path $projectRoot 'care_robot\.venv'
$venvPython = Join-Path $venvRoot 'Scripts\python.exe'
$requirements = Join-Path $projectRoot 'care_robot\requirements.txt'
$expectedVersion = '3.10'

if (-not (Test-Path -LiteralPath $venvPython)) {
    if ($PythonExe) {
        if (-not (Test-Path -LiteralPath $PythonExe)) {
            throw "Python 실행 파일을 찾을 수 없습니다: $PythonExe"
        }
        $bootstrap = $PythonExe
        $bootstrapArgs = @()
    } else {
        if (-not (Get-Command py -ErrorAction SilentlyContinue)) {
            throw 'Python 3.10을 설치하거나 -PythonExe 옵션으로 python.exe 경로를 지정하세요.'
        }
        $bootstrap = 'py'
        $bootstrapArgs = @('-3.10')
    }

    $baseVersion = & $bootstrap @bootstrapArgs -c 'import sys; print(f"{sys.version_info.major}.{sys.version_info.minor}")'
    if ($LASTEXITCODE -ne 0 -or ([string]$baseVersion).Trim() -ne $expectedVersion) {
        throw 'Python 3.10 실행 파일이 필요합니다. 설치하거나 -PythonExe로 경로를 지정하세요.'
    }

    & $bootstrap @bootstrapArgs -m venv $venvRoot
    if ($LASTEXITCODE -ne 0) {
        throw 'Python 가상 환경 생성에 실패했습니다. Python 3.10 설치를 확인하세요.'
    }
}

try {
    $venvVersion = & $venvPython -c 'import sys; print(f"{sys.version_info.major}.{sys.version_info.minor}")'
} catch {
    throw '기존 care_robot/.venv를 실행할 수 없습니다. 해당 환경을 확인한 뒤 다시 설치하세요.'
}
if ($LASTEXITCODE -ne 0 -or ([string]$venvVersion).Trim() -ne $expectedVersion) {
    throw 'care_robot/.venv가 Python 3.10 환경이 아닙니다. 해당 환경을 확인한 뒤 다시 설치하세요.'
}

& $venvPython -m pip install --upgrade pip
if ($LASTEXITCODE -ne 0) { throw 'pip 업데이트에 실패했습니다.' }

& $venvPython -m pip install torch torchvision --index-url https://download.pytorch.org/whl/cpu
if ($LASTEXITCODE -ne 0) { throw 'PyTorch 설치에 실패했습니다.' }

& $venvPython -m pip install -r $requirements
if ($LASTEXITCODE -ne 0) { throw '프로젝트 패키지 설치에 실패했습니다.' }

Write-Host 'Python 준비가 끝났습니다. Unity에서 ▶ 버튼을 누르세요.'
