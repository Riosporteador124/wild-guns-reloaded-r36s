#!/bin/bash
# ua_host is ARMhf even when PortMaster and the preparer are AArch64.
# Resolve aliases on tmpfs, since the ROMs partition is often exFAT.
pc32_aliases=(libMali.so libmali.so libEGL.so libEGL.so.1 libGLESv1_CM.so libGLESv1_CM.so.1
             libGLESv2.so libGLESv2.so.2 libGLESv3.so libgbm.so libgbm.so.1)
pc32_release_graphics() {
    local alias
    if [[ ${pc32_gpu_dir:-} == /tmp/pc32-gpu.???????? && -d $pc32_gpu_dir ]]; then
        for alias in "${pc32_aliases[@]}"; do rm -f -- "$pc32_gpu_dir/$alias" || true; done
        rmdir -- "$pc32_gpu_dir" || true
    fi
    pc32_gpu_dir=
}

pc32_hash_ok() {
    local sum
    [[ -s $1 ]] || return 1
    sum=$(sha256sum < "$1") || return 1
    [[ ${sum%% *} == "$2" ]]
}

pc32_profile_matches() {
    local id='v1.r13p0-01rel0.8747d14aec16ec21ac2b2da252c4ec5f' f
    case ${SDL_VIDEODRIVER:-auto} in auto|[Kk][Mm][Ss][Dd][Rr][Mm]) ;; *) return 1 ;; esac
    [[ -z ${DISPLAY:-} && -z ${WAYLAND_DISPLAY:-} && $(uname -r) == 4.4.* &&
       -c /dev/mali0 && -r /proc/device-tree/compatible ]] || return 1
    grep -aqF 'rockchip,rk3326' /proc/device-tree/compatible || return 1
    for f in /usr/lib/aarch64-linux-gnu/libMali.so /usr/lib64/libMali.so /usr/lib/libMali.so; do
        [[ -r $f ]] || continue
        LC_ALL=C grep -aqF -- "$id" "$f" 2>/dev/null && return 0
    done
    pc32_hash_ok /boot/Image 74fc69c7cf63fd54062cb8cba0c0e1f2ce90a62a8591fe97d34b51066d305b71
}

pc32_use_included() {
    local profile="$root/compat/rk3326-armhf" runtime="$root/compat/portlibs"
    local driver="$profile/libMali.so" loader="$runtime/ld-linux-armhf.so.3"
    local alias path obj
    if ! pc32_hash_ok "$driver" c02265ed3168d0be1313bc61f9e6832bf148a5e49bf4090d01e1626bfb17632c ||
       ! pc32_hash_ok "$profile/libdrm.so.2" a7da1dda85e6396fbcae9d8dad913118d5303a7970fa1eec7078ac33b0325beb ||
       ! pc32_hash_ok "$profile/libstdc++.so.6" d645196f285c921ad51fb34ab60f83e62c8f7189a3e9505f087395d6de8996e3; then
        echo '[pc32] Perfil ARMhf incompleto o dañado en compat/rk3326-armhf.'
        return 1
    fi
    [[ -x $loader ]] || chmod u+x "$loader" 2>/dev/null || return 1
    pc32_gpu_dir=$(mktemp -d /tmp/pc32-gpu.XXXXXXXX) || return 1
    for alias in "${pc32_aliases[@]}"; do
        ln -s -- "$driver" "$pc32_gpu_dir/$alias" || return 1
    done
    path="$pc32_gpu_dir:$profile:$runtime:$pc32_game_path"
    for obj in "$root/ua_host" "$driver"; do
        portlibs_probe "$loader" "$path" "$obj" || return 1
    done
    pc32_game_path=$path
    PORTLIBS_RUN=("$loader" --library-path "$path" "$root/ua_host")
    export SDL_VIDEO_EGL_DRIVER="$driver" SDL_VIDEO_GL_DRIVER="$driver" ANDROID_SHIM_LIBEGL="$driver"
    printf 'PORTCOMPAT_GRAPHICS=included-rk3326-g31-r13p0 abi=armhf SDL=private EGL=%s\n' "$driver"
}


pc32_gpu_dir=
pc32_prepare() {
    pc32_game_path=$1
    pc32_profile_matches || return 1
    if pc32_use_included; then return 0; fi
    pc32_release_graphics
    return 1
}
