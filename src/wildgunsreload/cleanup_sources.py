"""Remove consumed originals only after a successful, verified Windows or console install."""
import json
import os
from pathlib import Path, PurePosixPath
import stat
import subprocess
import zipfile

PENDING = '.source-cleanup.pending.json'
PROTECTED_DIRS = {'save','saves','savedata','savegame','savegames','userdata','home','backup','backups','.git'}
PROTECTED_NAMES = {'prod.keys','title.keys','leeme.txt','readme.txt','readme.md','version requerida.txt','game.rxdata','game.rvdata','game.rvdata2','playerprefs'}


def within(path,parent):
    try:Path(path).resolve().relative_to(Path(parent).resolve());return True
    except ValueError:return False


def saved_name(value):
    parts=[p.casefold() for p in PurePosixPath(value.replace('\\','/')).parts]
    if not parts:return False
    name=parts[-1]
    return (any(p in PROTECTED_DIRS for p in parts[:-1]) or name.endswith(('.sav','.save','.srm','.state','.settings','.savegame','.bak','.slot','.sav2')) or
            (name.startswith(('save','game')) and name.endswith(('.rxdata','.rxdata.bak','.rvdata','.rvdata2'))))


def archive_has_saves(root,path):
    suffix=path.suffix.casefold()
    if suffix not in ('.zip','.rar','.7z'):return False
    try:
        if suffix=='.zip':
            with zipfile.ZipFile(path) as z:return any(saved_name(n) for n in z.namelist())
        tools=[root/'setup/archive/7zzs',root/'tools/7zz',root/'7zz']
        if os.name=='nt':tools=[root/'tools/windows/7zip/7z.exe']
        tool=next((p for p in tools if p.is_file()),None)
        if tool is None:return True
        result=subprocess.run([str(tool),'l','-ba','-slt','--',str(path)],stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=30)
        if result.returncode:return True
        return any(saved_name(line[7:]) for line in result.stdout.decode('utf-8',errors='replace').splitlines() if line.startswith('Path = '))
    except (OSError,ValueError,zipfile.BadZipFile,subprocess.SubprocessError):return True


def pending(root):
    return (Path(root)/PENDING).is_file()


def identity(path):
    s=path.stat()
    return [s.st_dev,s.st_ino,s.st_size,s.st_mtime_ns]


def linked(p):
    return p.is_symlink() or (hasattr(p, 'is_junction') and p.is_junction())


def eligible(root,path):
    root=Path(root).resolve()
    gd=root/'gamedata'
    path=Path(path).absolute()
    if linked(gd) or not gd.is_dir() or not within(gd,root) or linked(path):return False
    try:
        relative=path.relative_to(gd)
        if not relative.parts or '..' in relative.parts or not within(path,gd):return False
        parts=[s.casefold() for s in relative.parts]
        if any(p in PROTECTED_DIRS for p in parts[:-1]):return False
        name=parts[-1]
        if name in PROTECTED_NAMES or name.startswith(('coloca aqui','coloca aquí')):return False
        if name.endswith(('.sav','.save','.srm','.state','.settings','.savegame','.bak','.slot','.sav2','.keys')):return False
        if name.startswith(('save','savedata','savegame','game')) and name.endswith(('.rxdata','.rxdata.bak','.rvdata','.rvdata2','.dat','.json','.bak')):return False
        parent=path.parent
        while parent!=gd:
            if linked(parent):return False
            parent=parent.parent
        return stat.S_ISREG(path.stat().st_mode)
    except (OSError,ValueError):return False


def capture(root,paths):
    root=Path(root).resolve()
    rows={}
    for selected in paths:
        selected=Path(selected)
        if selected.is_file() and eligible(root,selected):
            rows[selected.absolute().relative_to(root).as_posix()]=identity(selected)
    return {'schema':1,'files':rows}


def store(root,plan):
    root=Path(root).resolve()
    p=root/PENDING
    temp=p.with_name(p.name+'.next')
    if linked(temp) or linked(p):raise ValueError('Enlace en archivo de limpieza.')
    with temp.open('w',encoding='utf-8') as f:
        json.dump(plan,f,ensure_ascii=False)
        f.flush()
        os.fsync(f.fileno())
    temp.replace(p)


def finish(root,verified=False):
    if verified is not True:raise ValueError('No se borran originales sin verificar la instalacion.')
    root=Path(root).resolve()
    p=root/PENDING
    if not p.is_file():return {'removed':[]}
    plan=json.loads(p.read_text(encoding='utf-8'))
    report={'removed':[],'kept':[],'freed_bytes':0}
    parents=set()
    if not isinstance(plan,dict) or plan.get('schema')!=1 or not isinstance(plan.get('files'),dict):
        raise ValueError('Plan de limpieza no valido.')
    for name,old in plan['files'].items():
        relative=PurePosixPath(name)
        if '\\' in name or ':' in name or relative.is_absolute() or '..' in relative.parts or not relative.parts or relative.parts[0]!='gamedata':
            report['kept'].append([name,'unsafe path']);continue
        path=root.joinpath(*relative.parts)
        if not path.exists():continue
        if not eligible(root,path) or identity(path)!=old:
            report['kept'].append([name,'protected or changed since preparation']);continue
        if archive_has_saves(root,path):
            report['kept'].append([name,'archive may contain personal saves']);continue
        try:
            path.unlink()
            report['removed'].append(name)
            report['freed_bytes']+=old[2]
            parents.add(path.parent)
        except OSError as e:report['kept'].append([name,type(e).__name__])
    gd=root/'gamedata'
    for parent in sorted(parents,key=lambda x:len(x.parts),reverse=True):
        while parent!=gd and within(parent,gd) and not linked(parent):
            try:parent.rmdir()
            except OSError:break
            parent=parent.parent
    reports=root/'reports'
    reports.mkdir(exist_ok=True)
    (reports/'source-cleanup.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print('Limpieza de gamedata:',len(report['removed']),'archivos,',report['freed_bytes'],'bytes liberados.',flush=True)
    if report['kept']:print('Se conservaron archivos. Consulta reports/source-cleanup.json.',flush=True)
    p.unlink(missing_ok=True)
    return report


def wild_install(root,install,find_input,progress):
    root=Path(root).resolve()
    if (root/'game/installed.json').is_file() and not pending(root):
        return install(root)
    if not (pending(root) and (root/'game/installed.json').is_file()):
        selected=find_input(root/'gamedata')
        inputs=json.loads((root/'tools/inputs.json').read_bytes())
        used=[selected/name for name in inputs['game']] if selected.is_dir() else [selected]
        local=root/'gamedata/UnitySetup-Android-Support-for-Editor-5.5.0f3.exe'
        if local.is_file():
            import hashlib
            with local.open('rb') as stream:
                if hashlib.file_digest(stream,'sha256').hexdigest()=='e919a3cf0b3866a2f1b80918acd1d8b0a016aba847ec830cfba3be4f41666701':
                    used.append(local)
        store(root,capture(root,used))
        old=os.environ.get('DANI_DEFER_INSTALL_SUCCESS')
        os.environ['DANI_DEFER_INSTALL_SUCCESS']='1'
        try:install(root)
        finally:
            if old is None:os.environ.pop('DANI_DEFER_INSTALL_SUCCESS',None)
            else:os.environ['DANI_DEFER_INSTALL_SUCCESS']=old
    game=root/'game'
    if not (game/'installed.json').is_file():raise ValueError('La instalacion no ha terminado.')
    import hashlib
    def sha(path):
        h=hashlib.sha256()
        with path.open('rb') as f:
            for block in iter(lambda:f.read(4<<20),b''):h.update(block)
        return h.hexdigest()
    pins=json.loads((root/'tools/inputs.json').read_text(encoding='utf-8'))['unity']
    for name in ('libmain.so','libunity.so','libmono.so'):
        accepted={pin for path,pin in pins.items() if Path(path).name==name}
        if sha(game/'lib'/name) not in accepted:raise ValueError('Biblioteca instalada no verificada; se conservan los originales.')
    packages=[p for p in game.iterdir() if p.suffix.lower() in ('.apk','.obb') and p.is_file()]
    if not (game/'wildguns.apk').is_file() or not (game/'android_package.json').is_file():
        raise ValueError('Faltan datos preparados.')
    for path in packages:
        with zipfile.ZipFile(path) as z:
            if z.testzip():raise ValueError('Los datos preparados no pasan CRC; se conservan los originales.')
    finish(root,verified=True)
    progress(100,'INSTALACION COMPLETA','DATOS VERIFICADOS',1)
