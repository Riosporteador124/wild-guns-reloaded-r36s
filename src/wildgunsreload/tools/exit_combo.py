"""Watch SDL's mapped Back and Start buttons and close this Wild Guns session."""

import ctypes as c
import os
from pathlib import Path
import signal
import sys
import time


GAMECONTROLLER = 0x2000
BACK, START = 4, 6  # SDL_GameControllerButton


def sdl_function(library, name, result, *arguments):
    function = getattr(library, 'SDL_' + name)
    function.restype = result
    function.argtypes = arguments
    return function


class Controllers:
    def __init__(self):
        self.library = library = c.CDLL('libSDL2-2.0.so.0')
        self.handles = {}
        bind = lambda name, result, *args: sdl_function(library, name, result, *args)
        hint = bind('SetHint', c.c_int, c.c_char_p, c.c_char_p)
        hint(b'SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS', b'1')
        hint(b'SDL_NO_SIGNAL_HANDLERS', b'1')
        if bind('InitSubSystem', c.c_int, c.c_uint32)(GAMECONTROLLER) != 0:
            error = bind('GetError', c.c_char_p)()
            raise RuntimeError(error.decode(errors='replace'))
        mapping_file = os.environ.get('SDL_GAMECONTROLLERCONFIG_FILE')
        if mapping_file:
            rw = bind('RWFromFile', c.c_void_p, c.c_char_p, c.c_char_p)(os.fsencode(mapping_file), b'rb')
            if rw:
                bind('GameControllerAddMappingsFromRW', c.c_int, c.c_void_p, c.c_int)(rw, 1)
        add_mapping = bind('GameControllerAddMapping', c.c_int, c.c_char_p)
        for mapping in os.environ.get('SDL_GAMECONTROLLERCONFIG', '').splitlines():
            if mapping.strip() and not mapping.startswith('#'):
                add_mapping(os.fsencode(mapping))
        self.num_joysticks = bind('NumJoysticks', c.c_int)
        self.is_controller = bind('IsGameController', c.c_int, c.c_int)
        self.device_id = bind('JoystickGetDeviceInstanceID', c.c_int32, c.c_int)
        self.open = bind('GameControllerOpen', c.c_void_p, c.c_int)
        self.close = bind('GameControllerClose', None, c.c_void_p)
        self.name = bind('GameControllerName', c.c_char_p, c.c_void_p)
        self.button = bind('GameControllerGetButton', c.c_uint8, c.c_void_p, c.c_int)
        self.update = bind('GameControllerUpdate', None)
        self.pump = bind('PumpEvents', None)
        self.flush = bind('FlushEvents', None, c.c_uint32, c.c_uint32)
        self.quit = bind('QuitSubSystem', None, c.c_uint32)
        self.armed = set()
        self.next_scan = 0.0

    def refresh(self):
        active = {}
        for index in range(self.num_joysticks()):
            if not self.is_controller(index):
                continue
            instance = self.device_id(index)
            if instance < 0:
                continue
            handle = self.handles.get(instance)
            if handle is None:
                handle = self.open(index)
                if handle:
                    label = self.name(handle) or b'SDL gamepad'
                    print('[exit] Listening for SELECT + START on', label.decode(errors='replace'), flush=True)
            if handle:
                active[instance] = handle
        for instance in self.handles.keys() - active.keys():
            self.close(self.handles[instance])
            self.armed.discard(instance)
        self.handles = active

    def pressed(self):
        self.pump()
        self.flush(0x600, 0x65F)  # Joystick and game-controller events in this process
        now = time.monotonic()
        if now >= self.next_scan:
            self.refresh()
            self.next_scan = now + 0.5
        self.update()
        for instance, handle in self.handles.items():
            both = self.button(handle, BACK) and self.button(handle, START)
            if not both:
                self.armed.add(instance)
            elif instance in self.armed:
                return True
        return False

    def shutdown(self):
        for handle in self.handles.values():
            self.close(handle)
        self.quit(GAMECONTROLLER)


def game_identity(proc, root):
    try:
        exe = (proc/'exe').resolve(strict=True)
        if (proc/'cwd').resolve(strict=True) != root/'game':
            return None
        if exe != root/'ua_host':
            if exe != root/'compat'/'armhf'/'ld-linux-armhf.so.3':
                return None
            args = (proc/'cmdline').read_bytes().rstrip(b'\0').split(b'\0')
            if len(args) < 2 or Path(os.fsdecode(args[-2])).resolve() != root/'ua_host':
                return None
        fields = (proc/'stat').read_bytes().rsplit(b') ', 1)[1].split()
        return fields[19] if fields[0] != b'Z' else None
    except (OSError, IndexError):
        return None


def watch(pid, root):
    proc = Path('/proc') / str(pid)
    for _ in range(50):
        identity = game_identity(proc, root)
        if identity is not None:
            break
        time.sleep(0.02)
    else:
        return
    controllers = Controllers()
    try:
        next_check = 0.0
        while True:
            now = time.monotonic()
            if now >= next_check:
                if game_identity(proc, root) != identity:
                    return
                next_check = now + 0.5
            if controllers.pressed() and game_identity(proc, root) == identity:
                print('[exit] SELECT + START, closing Wild Guns Reloaded', flush=True)
                try:
                    os.kill(pid, signal.SIGTERM)
                except ProcessLookupError:
                    pass
                return
            time.sleep(0.02)
    finally:
        controllers.shutdown()


if __name__ == '__main__':
    try:
        watch(int(sys.argv[1]), Path(sys.argv[2]).resolve())
    except (OSError, RuntimeError) as error:
        print(f'[exit] Controller shortcut unavailable: {error}', file=sys.stderr)
