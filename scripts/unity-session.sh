# Source in Bash from the project root. Keep explicit paths and system installs.
unity_cloud=/workspace/.cave-dungeon/unity
if [[ -z "${UNITY_CLI_HOME:-}" ]] && ! command -v unity >/dev/null && [[ ! -x "$HOME/.unity/bin/unity" && -x "$unity_cloud/official-cli/bin/unity" ]]; then
    export UNITY_CLI_HOME="$unity_cloud/official-cli"
fi
if [[ -n "${UNITY_CLI_HOME:-}" ]] || ! command -v unity >/dev/null; then
    export PATH="${UNITY_CLI_HOME:-$HOME/.unity}/bin:$PATH"
fi
if ! command -v xvfb-run >/dev/null && [[ -x "$unity_cloud/os-root/usr/bin/xvfb-run" ]]; then
    export PATH="$PATH:$unity_cloud/os-root/usr/bin"
fi
export UNITY_PROJECT_PATH="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
unset unity_cloud
