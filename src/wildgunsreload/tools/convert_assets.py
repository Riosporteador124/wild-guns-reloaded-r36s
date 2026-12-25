"""Translate the shaders in this Unity 5.5 build without touching source data."""

import UnityPy
from pmunity.shaders import convert
from unity55_shaders import enable


VERSION = '5.5.0f3'
REQUIRED = {'Sprites/Default', 'SFC/wgVirtualDisplay', 'SFC/SFCIndexShader', 'Hidden/SFCPalDrawTexture'}


def convert_shaders(source, destination, tool):
    report = []
    candidates = sorted([*source.glob('*.assets'), source / 'Resources/unity_builtin_extra'])
    with enable():
        for path in candidates:
            asset = UnityPy.load(str(path))
            relative = path.relative_to(source)
            converted = []
            for obj in asset.objects:
                if obj.type.name != 'Shader':
                    continue
                tree = obj.read_typetree()
                result = convert.add_gles3_d3d11(tree, tool, precision='highp', unity=VERSION)
                report.append(dict(file=relative.as_posix(), path_id=obj.path_id, name=result.name,
                                   status=result.status, programs=result.programs, reason=result.why))
                if result.status == 'converted':
                    obj.save_typetree(tree)
                    converted.append(obj.path_id)
            if converted:
                target = destination / relative
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(asset.file.save())
                by_id = {o.path_id: o for o in UnityPy.load(str(target)).objects if o.type.name == 'Shader'}
                for path_id in converted:
                    if 9 not in by_id[path_id].read_typetree()['platforms']:
                        raise RuntimeError(f'Falta GLES3 en {relative}, objeto {path_id}')
    missing = REQUIRED - {row['name'] for row in report if row['status'] == 'converted'}
    if missing:
        raise RuntimeError('Shaders requeridos sin convertir: ' + ', '.join(sorted(missing)))
    return report
