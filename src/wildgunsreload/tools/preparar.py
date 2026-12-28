"""Build the native payload on the console from the owner's Windows data."""

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import signal
import subprocess
import tarfile
import zipfile


HERE = Path(__file__).resolve().parent
import sys
sys.path[:0]=[str(HERE), str(HERE.parent)]
from cleanup_sources import wild_install
DATA_NAME = 'WildGunsReloaded_Data'
UNITY_EXE = 'UnitySetup-Android-Support-for-Editor-5.5.0f3.exe'
UNITY_URL = 'https://download.unity3d.com/download_unity/38b4efef76f0/TargetSupportInstaller/' + UNITY_EXE
UNITY_SHA256 = 'e919a3cf0b3866a2f1b80918acd1d8b0a016aba847ec830cfba3be4f41666701'
ENGINE_LIB = 'Variations/mono/Release/Libs/armeabi-v7a'
DLL = 'Assembly-CSharp.dll'
HELPER = 'WildGunsLocal.dll'


def digest(path, algorithm='sha256'):
    with path.open('rb') as source:
        return hashlib.file_digest(source, algorithm).hexdigest()


def write_atomic(path, content):
    pending = path.with_name(path.name + '.part')
    pending.write_text(content, encoding='utf-8')
    pending.replace(path)


def status(percent, title, detail='', code=0):
    if code > 0 and os.environ.get('DANI_DEFER_INSTALL_SUCCESS')=='1':
        percent=99;code=0
    print(f'[{percent:3d}%] {title} {detail}', flush=True)
    target = os.environ.get('DANI_PREP_STATUS')
    if target:
        write_atomic(Path(target), f'{percent}\n{title}\n{detail}\n{code}\n')


def find_input(folder):
    folders = [folder / DATA_NAME, *(p / DATA_NAME for p in folder.iterdir() if p.is_dir())]
    candidates = [p for p in folders if p.is_dir()]
    candidates.extend(p for p in folder.iterdir() if p.is_file() and p.suffix.lower() in {'.rar', '.zip', '.7z'})
    if len(candidates) != 1:
        raise ValueError('Deja una copia de Windows en gamedata, en carpeta, RAR, ZIP o 7z.')
    return candidates[0]


def archive_files(archive, manifest):
    tool = str(HERE / ('windows/7zip/7z.exe' if os.name == 'nt' else '7zz'))
    listing = subprocess.check_output([tool, 'l', '-ba', '-slt', '-sccUTF-8', '--', str(archive)],
                                      encoding='utf-8', errors='strict')
    matches = {}
    for record in listing.replace('\r\n', '\n').split('\n\n'):
        fields = dict(line.split(' = ', 1) for line in record.splitlines() if ' = ' in line)
        name = fields.get('Path', '')
        path = PurePosixPath(name.replace('\\', '/'))
        if path.is_absolute() or '..' in path.parts or ':' in name or DATA_NAME not in path.parts:
            continue
        index = path.parts.index(DATA_NAME)
        relative = PurePosixPath(*path.parts[index + 1:]).as_posix()
        if relative not in manifest:
            continue
        if (fields.get('Folder') == '+' or fields.get('Encrypted') == '+' or
                'Symbolic Link' in fields or 'Hard Link' in fields or
                any(attr.startswith('l') for attr in fields.get('Attributes', '').split()) or
                int(fields.get('Size', -1)) != manifest[relative]['size'] or relative in matches):
            raise ValueError('Archivo inesperado dentro de los datos de Wild Guns.')
        matches[relative] = path
    if matches.keys() != manifest.keys():
        raise ValueError('El archivo no contiene los datos completos de la edición de Windows compatible.')
    roots = {str(path)[:-(len(relative) + 1)] for relative, path in matches.items()}
    if len(roots) != 1:
        raise ValueError('El archivo mezcla varias carpetas del juego.')
    return tool, next(iter(roots)), matches


def extract(source, directory, manifest):
    directory.mkdir(exist_ok=True)
    if source.is_dir():
        target = directory / DATA_NAME
        for name in manifest:
            original = source / name
            if not original.resolve().is_relative_to(source.resolve()) or not original.is_file():
                raise ValueError(f'Falta {name} en los datos de Windows.')
            pending = target / name
            pending.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(original, pending)
    else:
        tool, relative, files = archive_files(source, manifest)
        names = directory / 'members.txt'
        names.write_text('\n'.join(str(name) for name in files.values()) + '\n', encoding='utf-8')
        subprocess.run([tool, 'x', '-y', '-spd', '-scsUTF-8', '-bsp0', '-bso0', '-o' + str(directory),
                        str(source), '@' + str(names)], check=True)
        target = directory / relative
    for name, expected in manifest.items():
        path = target / name
        if not path.resolve().is_relative_to(directory.resolve()) or path.stat().st_size != expected['size'] or digest(path) != expected['sha256']:
            raise ValueError(f'La revisión de Windows no coincide en {name}.')
    return target


def engine(root, work, hashes):
    from pmunity import player

    local = root / 'gamedata' / UNITY_EXE
    dest = work / 'unity-player'
    expected = hashes['unity']
    if not all((dest / name).is_file() and digest(dest / name) == sha for name, sha in expected.items()):
        status(32, 'PREPARANDO UNITY 5.5', 'MOTOR ARMV7 OFICIAL')
        if local.is_file() and digest(local) != UNITY_SHA256:
            raise ValueError('El instalador local de Unity tiene un hash distinto al oficial.')
        try:
            player.fetch('5.5.0f3', str(dest), installer=str(local) if local.is_file() else UNITY_URL)
        except (OSError, ValueError, SystemExit) as error:
            raise RuntimeError('No pude leer Unity. Usa Internet o copia el módulo oficial en gamedata.') from error
    for name, sha in expected.items():
        if digest(dest / name) != sha:
            raise ValueError(f'El binario oficial de Unity no coincide: {name}.')
    return dest


def patch_managed(source, work, hashes):
    if os.name == 'nt':
        dotnet_bin = HERE / 'windows/dotnet/dotnet.exe'
    else:
        dotnet = work / 'dotnet'
        archive = HERE / 'dotnet-runtime.tar.gz'
        if digest(archive, 'sha512') != hashes['dotnet_sha512']:
            raise ValueError('El runtime del preparador no coincide con la distribución de Microsoft.')
        dotnet.mkdir(exist_ok=True)
        with tarfile.open(archive) as package:
            package.extractall(dotnet, filter='data')
        dotnet_bin = dotnet / 'dotnet'
    result = work / DLL
    patch = HERE / 'managed'
    env = dict(os.environ, DOTNET_SYSTEM_GLOBALIZATION_INVARIANT='1', DOTNET_CLI_TELEMETRY_OPTOUT='1',
               DOTNET_NOLOGO='1', DOTNET_CLI_HOME=str(work))
    subprocess.run([str(dotnet_bin), str(patch/'PatchManaged.dll'), str(source/'Managed'/DLL),
                    str(patch/HELPER), str(result)], env=env, check=True)
    return result, patch / HELPER


def install(root):
    if os.name == 'nt' and (root / 'game/installed.json').is_file():
        if not all((root/'game'/n).is_file() for n in ['wildguns.apk','lib/libmain.so','lib/libunity.so','lib/libmono.so']):
            raise ValueError('La instalacion anterior esta incompleta. Conserva game/data.')
        status(100,'DATOS YA PREPARADOS','',1)
        return
    source = find_input(root / 'gamedata')
    manifest = json.loads((HERE / 'inputs.json').read_text(encoding='utf-8'))
    work = root / '.preparacion'
    work.mkdir(exist_ok=True)
    if work.resolve() != work or not work.is_relative_to(root):
        raise ValueError('Ruta de preparación inválida.')
    if shutil.disk_usage(root).free < 1150 * 1024 * 1024:
        raise ValueError('Se necesitan unos 1.2 GB libres en la tarjeta durante la preparación.')
    identity = [str(source), source.stat().st_size, source.stat().st_mtime_ns, manifest['recipe']]
    extraction = work / 'original'
    checkpoint = work / 'source.json'
    cached = json.loads(checkpoint.read_text(encoding='utf-8')) if checkpoint.is_file() else {}
    original = work / cached.get('path', 'sin-extraer')
    if cached.get('input') != identity or not (original / 'globalgamemanagers').is_file():
        status(8, 'EXTRAYENDO LOS DATOS DE WINDOWS', 'COMPROBANDO LA EDICION')
        original = extract(source, extraction, manifest['game'])
        write_atomic(checkpoint, json.dumps({'input': identity, 'path': original.relative_to(work).as_posix()}))

    official = engine(root, work, manifest)
    from convert_assets import VERSION, convert_shaders
    from pmunity import android_data, unity_version
    from pmunity.shaders.dxbc import Translator

    if str(unity_version.of_data(str(original))) != VERSION:
        raise ValueError(f'Los datos deben usar Unity {VERSION}.')
    converted = work / 'converted'
    shader_checkpoint = work / 'shaders.json'
    conversion = json.loads(shader_checkpoint.read_text(encoding='utf-8')) if shader_checkpoint.is_file() else {}
    if conversion.get('input') != identity or not (converted / 'globalgamemanagers').is_file():
        status(49, 'CONVIRTIENDO LOS SHADERS A GLES3', 'CONSERVANDO LAS TEXTURAS')
        shutil.copytree(original, converted, dirs_exist_ok=True)
        with Translator(str(HERE / ('windows/pmhlslcc.exe' if os.name == 'nt' else 'pmhlslcc'))) as translator:
            report = convert_shaders(original, converted, translator)
        write_atomic(shader_checkpoint, json.dumps({'input': identity, 'report': report}))

    status(67, 'APLICANDO CONTROLES Y GUARDADO LOCAL')
    from upgrade_opt import RECIPE_TAG, patch_ggm_dpad, sha256_bytes, write_opt_marker
    ggm_path = converted / 'globalgamemanagers'
    ggm_patched, _ = patch_ggm_dpad(ggm_path.read_bytes())
    ggm_path.write_bytes(ggm_patched)
    patched, helper = patch_managed(original, work, manifest)
    status(78, 'EMPAQUETANDO EL JUEGO', 'OPTIMIZANDO LOS RECURSOS DE CARGA')
    build = work / 'android'
    android_data.main(['--src', str(converted), '--pkg', str(official), '--out', str(build),
                       '--name', 'wildguns', '--package', 'com.portlandia.wildguns', '--graphics-apis', '11',
                       '--mt-rendering', 'off', '--any-unity-version', '--no-video-shader', '--pack', 'all',
                       '--managed-file', str(patched), '--managed-file', str(helper)])
    output = build / 'zip'
    with zipfile.ZipFile(output / 'wildguns.apk') as apk:
        for path in (patched, helper):
            if apk.read('assets/bin/Data/Managed/' + path.name) != path.read_bytes():
                raise ValueError(f'El APK generado no contiene {path.name}.')
        bad = apk.testzip()
        if bad is not None:
            raise ValueError(f'El APK generado contiene una entrada dañada: {bad}.')

    status(97, 'VERIFICANDO LOS ARCHIVOS DE ARRANQUE')
    game = root / 'game'
    game.mkdir(exist_ok=True)
    if game.resolve() != game:
        raise ValueError('Ruta del juego inválida.')
    for library in (official / ENGINE_LIB).glob('*.so'):
        (output / 'lib').mkdir(exist_ok=True)
        shutil.copyfile(library, output / 'lib' / library.name)
    for file in (p for p in output.rglob('*') if p.is_file()):
        dest = game / file.relative_to(output)
        dest.parent.mkdir(parents=True, exist_ok=True)
        file.replace(dest)
    write_opt_marker(game, sha256_bytes(RECIPE_TAG + helper.read_bytes() +
                                       (HERE / 'managed' / 'PatchManaged.dll').read_bytes()))
    write_atomic(game / 'installed.json', json.dumps({'recipe': manifest['recipe'], 'version': VERSION}))
    shutil.rmtree(work)
    status(100, 'INSTALACION COMPLETA', 'DATOS LISTOS' if os.name == 'nt' else 'ABRIENDO WILD GUNS RELOADED', 1)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root', type=Path)
    args = parser.parse_args()

    def stop(_signal, _frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, stop)
    try:
        wild_install(args.root.resolve(), install, find_input, status)
    except KeyboardInterrupt:
        return 125
    except (OSError, ValueError, RuntimeError, SystemExit, subprocess.SubprocessError) as error:
        status(0, 'INSTALACION PENDIENTE', str(error).splitlines()[0], -1)
        raise
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
