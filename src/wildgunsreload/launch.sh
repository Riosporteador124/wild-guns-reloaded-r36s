#!/bin/bash
set -u
root=$1
shift
cd -- "$root" || exit 2
ulimit -c 0
mkdir -p reports
report="$root/reports/latest.log"
exec >"$report" 2>&1

source "$root/compat/portcompat.sh"
portcompat_detect
portcompat_load_control Y
if [[ $PORTLANDIA_KERNEL_ARCH != aarch64 ]]; then
    echo 'Wild Guns requiere Linux ARM64 con compatibilidad ARM de 32 bits.'
    exit 2
fi
portcompat_controls /opt/inttools/gamecontrollerdb.txt
portcompat_apply_backends
portcompat_report

lock=/tmp/ports-android-display.lock
if [[ -r $lock ]]; then exec 9<"$lock"; else exec 9>>"$lock"; fi
portcompat_lock 9 10 || exit 3

loader=$(portcompat_find_arm32_loader || true)
host="$root/ua_host"
chmod u+x "$host" 2>/dev/null || true
arm_libs=$(portcompat_arm32_libdirs)
game="$root/game"
system_path="${arm_libs}${LD_LIBRARY_PATH:+:${LD_LIBRARY_PATH}}"
game_path="$game/lib${system_path:+:$system_path}"
private="$root/compat/armhf"
private_loader="$private/ld-linux-armhf.so.3"
use_private=0

# Some older loaders print missing symbol versions but return success for --list.
can_load_host(){
    local listing
    listing=$(LC_ALL=C LD_PRELOAD= "$1" --library-path "$2" --list "$host" 2>&1) || {
        printf '%s\n' "$listing"
        return 1
    }
    printf '%s\n' "$listing"
    [[ $listing != *'not found'* && $listing != *'undefined symbol'* ]]
}
if [[ -x /lib/ld-linux-armhf.so.3 && -n $loader ]] && can_load_host "$loader" "$game_path"; then
    echo '[wildguns] Bibliotecas ARMv7 del sistema.'
else
    chmod u+x "$private_loader" 2>/dev/null || true
    game_path="$private:$game_path"
    echo '[wildguns] Usando las bibliotecas ARMv7 incluidas en el port.'
    can_load_host "$private_loader" "$game_path" || exit 2
    use_private=1
fi

if [[ ! -s $root/game/installed.json || -f $root/.source-cleanup.pending.json ]]; then
    bash "$root/tools/setup.sh" "$root" || exit $?
fi
if [[ ${1:-} == --prepare-only ]]; then exit 0; fi
for required in wildguns.apk android_package.json lib/libmain.so lib/libmono.so lib/libunity.so; do
    if [[ ! -s $game/$required ]]; then
        echo "Instalación incompleta ($required). Borra solo game/installed.json para reanudar el preparador."
        exit 4
    fi
done

watch_python=$(command -v python3 || printf '%s' "$root/tools/python/bin/python3.12")

# One-time automatic v4 optimization upgrade for existing installations (no backups, saves untouched)
if [[ -x $watch_python && -f $root/tools/upgrade_opt.py ]]; then
    env -u LD_LIBRARY_PATH -u LD_PRELOAD "$watch_python" -I -B "$root/tools/upgrade_opt.py" "$root" || true
fi

export UA_PAD_NAME='Xbox 360 Controller' UA_KEYMAP='r3:f8'
export UA_DISPLAY=sdl UA_SDK_INT=22 UA_FPS=1
export UA_FRAME_RATE=${UA_FRAME_RATE:-60}
export UA_SWAP_INTERVAL=${UA_SWAP_INTERVAL:-0}
export UA_FAST_CLOCK=${UA_FAST_CLOCK:-force}
export UA_GL_DSCLEAR=${UA_GL_DSCLEAR:-1}
export UA_GL_SAMECLEAR=${UA_GL_SAMECLEAR:-1}
export WILDGUNS_BLOOM_MODE=${WILDGUNS_BLOOM_MODE:-off}
export WILDGUNS_BLOOM_PASSES=${WILDGUNS_BLOOM_PASSES:-1}
export SDL_GAMECONTROLLER_USE_BUTTON_LABELS=0
unset UA_INPUT_SCRIPT UA_RENDER_SCALE UA_RENDER_SIZE UA_GL_MEMO LD_PRELOAD
if [[ $(uname -r) == 4.4.* && -c /dev/mali0 && -z ${SDL_VIDEODRIVER:-} ]]; then
    export SDL_VIDEODRIVER=kmsdrm
fi
audio_path=$PATH
if [[ -z ${ANDROID_SLES_OUTPUT:-} && -z ${ANDROID_SLES_DEVICE:-} && -z ${ANDROID_SLES_PIPE_CMD:-} ]]; then
    case ${SDL_AUDIODRIVER:-auto} in
        pulseaudio|pipewire|auto)
            if [[ -n ${XDG_RUNTIME_DIR:-} ]] &&
               { { [[ -S $XDG_RUNTIME_DIR/pulse/native ]] && command -v pacat >/dev/null; } ||
                 { [[ -S $XDG_RUNTIME_DIR/pipewire-0 ]] && command -v pw-cat >/dev/null; }; }; then
                export ANDROID_SLES_OUTPUT=pipe
            fi ;;
    esac
    if [[ -z ${ANDROID_SLES_OUTPUT:-} && $(uname -r) == 4.4.* &&
          ( ${SDL_AUDIODRIVER:-auto} == alsa || ${SDL_AUDIODRIVER:-auto} == auto ) ]]; then
        if WILDGUNS_APLAY=$(type -P aplay); then
            export ANDROID_SLES_OUTPUT=pipe WILDGUNS_APLAY
            if command -v python3 >/dev/null && [[ -f $root/tools/audio/aplay ]]; then
                [[ -x $root/tools/audio/aplay ]] || chmod u+x "$root/tools/audio/aplay" 2>/dev/null || true
                if [[ -x $root/tools/audio/aplay ]]; then
                    audio_path="$root/tools/audio:$PATH"
                    export WILDGUNS_AUDIO_LOG="$root/reports/audio.log"
                    : >"$WILDGUNS_AUDIO_LOG"
                fi
            fi
        fi
    fi
fi
export ANDROID_SLES_APLAY_DEVICES=${ANDROID_SLES_APLAY_DEVICES:-"default plughw:0,0"}
printf '[wildguns/audio] salida=%s SDL=%s ALSA=%s\n' "${ANDROID_SLES_OUTPUT:-auto}" "${SDL_AUDIODRIVER:-auto}" "$ANDROID_SLES_APLAY_DEVICES"

source "$root/compat/portlibs.sh" || exit 4
source "$root/compat/armhf-graphics.sh" || exit 4
child= exit_watcher= clock_guard= clock_started=0
run_clocks(){
    [[ -x $watch_python && -f $root/port_clocks.py ]] || return 0
    if [[ $(id -u) == 0 ]]; then
        env -u LD_LIBRARY_PATH -u LD_PRELOAD "$watch_python" -I -B "$root/port_clocks.py" "$@"
    elif command -v sudo >/dev/null 2>&1; then
        sudo -n env -u LD_LIBRARY_PATH -u LD_PRELOAD "$watch_python" -I -B "$root/port_clocks.py" "$@" 2>/dev/null ||
            env -u LD_LIBRARY_PATH -u LD_PRELOAD "$watch_python" -I -B "$root/port_clocks.py" "$@" 2>/dev/null || true
    else
        env -u LD_LIBRARY_PATH -u LD_PRELOAD "$watch_python" -I -B "$root/port_clocks.py" "$@" 2>/dev/null || true
    fi
}
cleanup(){
    result=$?
    trap - EXIT HUP INT TERM
    if [[ -n $exit_watcher ]]; then
        kill -TERM "$exit_watcher" 2>/dev/null || true
        wait "$exit_watcher" 2>/dev/null || true
    fi
    if [[ -n $clock_guard ]]; then
        kill -TERM "$clock_guard" 2>/dev/null || true
        wait "$clock_guard" 2>/dev/null || true
    fi
    if [[ -n $child ]] && kill -0 "$child" 2>/dev/null; then
        kill -TERM "$child" 2>/dev/null || true
        wait "$child" 2>/dev/null || true
    fi
    if [[ $clock_started == 1 ]]; then
        run_clocks restore || true
    fi
    pc32_release_graphics
    portcompat_finish
    printf 'exit=%s\n' "$result"
    exit "$result"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM HUP

if [[ ${WILDGUNS_STOCK_PROFILE:-1} == 1 && -x $watch_python && -f $root/port_clocks.py ]]; then
    if run_clocks start; then
        clock_started=1
    fi
fi

portcompat_before_exec "$host" || true
if pc32_prepare "$game/lib${system_path:+:$system_path}"; then
    game_path=$pc32_game_path
    private_loader="$root/compat/portlibs/ld-linux-armhf.so.3"
    use_private=1
fi
(
    cd -- "$game" || exit 2
    export PATH="$audio_path"
    if [[ $use_private == 1 ]]; then
        exec "$private_loader" --library-path "$game_path" "$host" "$game"
    fi
    LD_LIBRARY_PATH="$game_path" exec "$host" "$game"
) &
child=$!
printf '200\n' >"/proc/$child/oom_score_adj" 2>/dev/null || true
if [[ $clock_started == 1 ]]; then
    run_clocks guard "$child" >/dev/null 2>&1 &
    clock_guard=$!
fi
if [[ -x $watch_python ]]; then
    env -u LD_LIBRARY_PATH -u LD_PRELOAD "$watch_python" -I -S "$root/tools/exit_combo.py" "$child" "$root" &
    exit_watcher=$!
fi
wait "$child"
result=$?
child=
exit "$result"
