#!/bin/bash
# Launch the AArch64 installer UI independently of the ARMhf game.
port_progress() {
    local ui=$1 compat=$2 system=/lib/ld-linux-aarch64.so.1 listing
    local loader="$2/ld-linux-aarch64.so.1"
    shift 2
    if [[ -x $system && -x $ui ]] &&
       listing=$(LC_ALL=C "$system" --list "$ui" 2>&1) &&
       [[ $listing != *'not found'* && $listing != *'undefined symbol'* ]]; then
        "$ui" "$@"
    else
        [[ -x $loader ]] || chmod u+x "$loader" || return 2
        "$loader" --library-path "$compat/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" "$ui" "$@"
    fi
}
