#!/bin/bash
set -u
root=$1
tools="$root/tools"
python="$tools/python/bin/python3.12"
chmod u+x "$python" "$tools/7zz" "$tools/pmhlslcc" "$tools/progress" 2>/dev/null || true
unset LD_PRELOAD LD_LIBRARY_PATH PYTHONPATH
export PYTHONHOME="$tools/python" PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1
[[ ! -r /etc/ssl/certs/ca-certificates.crt ]] || export SSL_CERT_FILE=/etc/ssl/certs/ca-certificates.crt
runner=("$python")
if ! "$python" -B -c 'import UnityPy' >/dev/null 2>&1; then
    loader="$tools/python-compat/ld-linux-aarch64.so.1"
    chmod u+x "$loader" 2>/dev/null || true
    runner=("$loader" --library-path "$tools/python/lib:$tools/python-compat/lib" "$python")
fi

ui=$(mktemp -d /tmp/wildguns-setup.XXXXXXXX) || exit 2
export DANI_PREP_STATUS="$ui/status"
printf '1\nVERIFICANDO DATOS DE WINDOWS\nPREPARANDO EL PORT\n0\n' >"$DANI_PREP_STATUS"
child=
clean(){
    result=$?
    trap - EXIT HUP INT TERM
    if [[ -n $child ]] && kill -0 "$child" 2>/dev/null; then
        kill -TERM "$child" 2>/dev/null || true
        wait "$child" 2>/dev/null || true
    fi
    rm -f -- "$ui/status" "$ui/status.part"
    rmdir -- "$ui" 2>/dev/null || true
    exit "$result"
}
trap clean EXIT
trap 'exit 125' INT TERM HUP
"${runner[@]}" -B "$tools/preparar.py" "$root" >"$root/reports/setup.log" 2>&1 &
child=$!
if [[ ${WILDGUNS_SETUP_UI:-1} == 1 ]]; then
    "$tools/progress" "$DANI_PREP_STATUS" "$child" 'WILD GUNS RELOADED'
    case $? in
        125) exit 125 ;;
        2) echo 'El firmware no pudo mostrar el progreso. Revisa reports/setup.log.' ;;
    esac
fi
wait "$child"
result=$?
child=
exit "$result"
