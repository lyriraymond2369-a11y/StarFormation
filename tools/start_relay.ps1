# StarFormation local AI relay & auto-review launcher
# Examples:
#   .\tools\start_relay.ps1                       # Continuous watch mode (auto-review + relay fallback)
#   .\tools\start_relay.ps1 --once                # Process current TASK_BOARD.md once and exit
#   .\tools\start_relay.ps1 --once --no-clipboard --no-toast
#   .\tools\start_relay.ps1 --once --dry-run
$ErrorActionPreference = 'Stop'
$env:PYTHONUTF8 = '1'
python "$PSScriptRoot\relay_assistant.py" @args
