"""Build the four Windows patch variants and their local/HTTPS catalog."""
import hashlib
import base64
import gzip
import json
import runpy
import shutil
import struct
import tempfile
import zipfile
from pathlib import Path


SOURCE = Path(__file__).resolve().parent / '发布版本/GUGU汉化/制作素材'
VERSION = '101.24.2'
STEM = 'ShooterGame-Windows_P'


def original_font(generator, pak):
    index = struct.unpack_from('<Q', pak, len(pak) - 204)[0]
    directory, size = struct.unpack_from('<QQ', pak, index + 70)
    for path, _, entry in generator['directory_refs'](pak[directory:directory + size]):
        if path.endswith('.ufont'):
            offset = struct.unpack_from('<I', pak, index + 114 + entry)[0]
            resource = generator['extract_entry'](pak, offset)
            return resource[4:4 + struct.unpack_from('<I', resource)[0]]
    raise ValueError('基包缺少字体')


def package_info(path, edition, font):
    with path.open('rb') as stream:
        digest = hashlib.file_digest(stream, 'sha256').hexdigest()
    hashes = {}
    with zipfile.ZipFile(path) as archive:
        for ext in ('pak', 'ucas', 'utoc'):
            with archive.open(f'{STEM}.{ext}') as stream:
                hashes[ext] = hashlib.file_digest(stream, 'sha256').hexdigest()
    return dict(Version=VERSION, Edition=edition, Font=font, File=path.name,
                Size=path.stat().st_size, Sha256=digest, Hashes=hashes)


def component(output, kind, files):
    # Stable metadata makes an unchanged component reusable across releases.
    with tempfile.TemporaryDirectory(dir=output) as temp:
        path = Path(temp) / 'part.zip'
        with zipfile.ZipFile(path, 'w') as archive:
            for name, data in files.items():
                archive.writestr(zipfile.ZipInfo(name), data, compress_type=zipfile.ZIP_DEFLATED)
        with path.open('rb') as stream:
            sha = hashlib.file_digest(stream, 'sha256').hexdigest()
        name = f'GUGU-{kind}-{sha}.zip'
        size = path.stat().st_size
        path.replace(output / name)
        return dict(File=name, Size=size, Sha256=sha)


def split_packages(packages, archives, generator, history=()):
    output = SOURCE.parent / 'Components'
    output.mkdir(exist_ok=True)
    core = None
    for item in packages:
        with zipfile.ZipFile(archives / item['File']) as z:
            if core is None:
                common = {STEM+'.'+ext: z.read(STEM+'.'+ext) for ext in ('ucas','utoc')}
                core = component(output, 'core', common)
                del common
            for ext in ('ucas','utoc'):
                if item['Hashes'][ext] != packages[0]['Hashes'][ext]:
                    raise ValueError('基础资源不一致')
            pak = z.read(STEM+'.pak')
            if hashlib.sha256(pak).hexdigest() != item['Hashes']['pak']:
                raise ValueError('PAK 与清单不符')
            index = struct.unpack_from('<Q', pak, len(pak)-204)[0]
            directory, size = struct.unpack_from('<QQ', pak, index+70)
            entries = sorted((struct.unpack_from('<I',pak,index+114+ref)[0], name)
                             for name,_,ref in generator['directory_refs'](pak[directory:directory+size]))
            text, font, layout = bytearray(), None, []
            if entries[0][0] != 0:
                raise ValueError('未知 PAK 头部')
            for (start, name), (end, _) in zip(entries, entries[1:]+[(index,'')]):
                raw = pak[start:end]
                if name.endswith('.ufont'):
                    if font is not None and font != raw:
                        raise ValueError('此包有多种字体，不能复用同一字体块')
                    font = raw
                    layout.append(-len(raw))
                else:
                    text.extend(raw)
                    layout.append(len(raw))
            if not font or not text:
                raise ValueError('缺少字体或翻译')
            licenses = {n:z.read(n) for n in sorted(z.namelist()) if 'OFL' in n}
            item['Parts'] = dict(Core=core, Text=component(output,'text',{'text.bin':text}),
                Typeface=component(output,'font',{'font.bin':font, **licenses}), Layout=layout,
                Index=base64.b64encode(gzip.compress(pak[index:],mtime=0)).decode('ascii'))
    # Keep older combinations identifiable for in-place upgrades and rollbacks.
    catalog = json.dumps([*packages, *history],indent=2)+'\n'
    (output/'catalog.json').write_text(catalog,encoding='utf-8')
    return catalog


def main():
    generator = runpy.run_path(str(SOURCE / '生成汉化包.py'))
    if generator['VERSION'] != VERSION:
        raise ValueError('制作素材与发布版本不一致')
    tracked = Path(__file__).resolve().parent / 'Patches/catalog.json'
    history = [p for p in json.loads(tracked.read_text(encoding='utf-8-sig'))
               if p['Version'] != VERSION] if tracked.exists() else []
    with generator['BASE'].open('rb') as stream:
        if hashlib.file_digest(stream, 'sha256').hexdigest() != generator['BASE_SHA256']:
            raise ValueError('基包校验失败')
    rules = json.loads((SOURCE / '普通版名称规则.json').read_text('utf-8-sig'))
    output = SOURCE.parent / 'Patches'
    output.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=SOURCE) as temp, zipfile.ZipFile(generator['BASE']) as source:
        fonts = {'Noto': (SOURCE / 'NotoSansSC-Medium.ttf').read_bytes(),
                 'YunQ': original_font(generator, source.read(generator['SOURCE_STEM'] + '.pak'))}
        packages = []
        for edition, names in [('Standard', rules), ('Bilingual', None)]:
            for font, data in fonts.items():
                path = Path(temp) / f'GUGU-{VERSION}-{edition}-{font}.zip'
                generator['write_package'](path, source, data, names)
                packages.append(package_info(path, edition, font))
                print(path.name, flush=True)
        catalog = Path(temp) / 'catalog.json'
        catalog.write_text(split_packages(packages, Path(temp), generator, history), encoding='utf-8')
        for package in packages:
            (Path(temp) / package['File']).replace(output / package['File'])
        catalog.replace(output / catalog.name)
        tracked.parent.mkdir(exist_ok=True)
        tracked.write_bytes((output / catalog.name).read_bytes())
        generator['RELEASE'].mkdir(exist_ok=True)
        for edition, key in [('Standard','STANDARD_OUTPUT'), ('Bilingual','OUTPUT')]:
            shutil.copyfile(output / f'GUGU-{VERSION}-{edition}-Noto.zip', generator[key])


if __name__ == '__main__':
    import sys
    if sys.argv[1:] == ['--split-existing']:
        archives = SOURCE.parent / 'Patches'
        tracked = Path(__file__).resolve().parent / 'Patches/catalog.json'
        existing = json.loads(tracked.read_text(encoding='utf-8-sig'))
        packages = [p for p in existing if p['Version'] == VERSION]
        history = [p for p in existing if p['Version'] != VERSION]
        if len(packages) != 4:
            raise ValueError('请先生成当前版本的四个整包')
        for item in packages:
            info = package_info(archives/item['File'], item['Edition'], item['Font'])
            if any(info[k] != item[k] for k in info):
                raise ValueError('原包与清单不匹配')
        tracked.write_text(split_packages(packages, archives, runpy.run_path(str(SOURCE/'生成汉化包.py')), history), encoding='utf-8')
    else:
        main()
