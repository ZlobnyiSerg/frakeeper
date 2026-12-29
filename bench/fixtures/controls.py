"""Create artificial focus targets and test import cases. No user media is read."""
import hashlib
import json
import random
import shutil
import subprocess
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

out = Path(sys.argv[1])
raw = Path(sys.argv[2])
def sha(p):
    with p.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()
raw_hash = "250784580ea527442c09004417bb0eead484f2bf3ee8f9121a776ac65bb50d0f"
if sha(raw) != raw_hash:
    raise ValueError('Expected the CC0 Sony test file specified in README')
out.mkdir(parents=True, exist_ok=False)
for folder in ('focus', 'variant', 'first', 'card', 'edge/one', 'edge/two'):
    (out / folder).mkdir(parents=True)

def chart(seed):
    rng = random.Random(seed)
    img = Image.new('RGB', (1600, 1080), '#dadde0')
    draw = ImageDraw.Draw(img)
    for i in range(390):
        x, y = rng.randrange(1600), rng.randrange(1080)
        size = rng.randrange(5, 170)
        colour = tuple(rng.randrange(24, 230) for _ in range(3))
        draw.rectangle((x, y, x + size, y + size), fill=colour, outline=(36,39,42), width=3)
    for i in range(260, 2, -7):
        draw.ellipse((800-i,540-i,800+i,540+i), fill='#f4f4f4' if i % 2 else '#181818')
    return img

def save(img, path, minute, sub, quality=94, bias=None):
    img.save(path, quality=quality, subsampling=0)
    stamp = f'2023:08:12 00:{minute:02d}:00'
    cmd = ['exiftool','-q','-overwrite_original','-Make=Test','-Model=FocusTarget',
           '-DateTimeOriginal='+stamp,'-CreateDate='+stamp,'-OffsetTimeOriginal=+03:00',
           f'-SubSecTimeOriginal={sub:03d}']
    if bias is not None:
        cmd.append(f'-ExposureCompensation={bias}')
    subprocess.run(cmd+[str(path)],check=True)

labels = []
for k, best in enumerate([1,0,2]):
    base = chart(11+k)
    paths=[]
    for j in range(3):
        name=f'CHART{k+1}{j+1}.JPG'
        image=base if j==best else base.filter(ImageFilter.GaussianBlur(2.0 if j==(best+1)%3 else 4.0))
        save(image, out/'focus'/name, k+1, 100+j*150)
        paths.append(name)
    labels.append({'group':paths, 'acceptable':[paths[best]]})
base = chart(70)
save(base,out/'variant/ORIGINAL.JPG',20,100)
save(base.resize((800,540)),out/'variant/SMALL.JPG',20,100,64)
save(base.convert('L').convert('RGB'),out/'variant/MONO.JPG',20,100)
shutil.copyfile(out/'variant/ORIGINAL.JPG',out/'variant/REPEAT.JPG')
for i in range(2):
    save(chart(51+i),out/('edge/one' if i==0 else 'edge/two')/'SAME.JPG',30,100)
chart(99).save(out/'edge/NODATE.JPG',quality=95)
for i,ev in enumerate([-1,0,1]):
    save(chart(55).point(lambda x: min(255,round(x*2**ev))),out/f'edge/BRACKET{i+1}.JPG',40,i*150,92,ev)

jpg=out/'first/PAIR.JPG'
with jpg.open('wb') as f:
    subprocess.run(['exiftool','-b','-PreviewImage',str(raw)],stdout=f,check=True)
with Image.open(jpg) as img:
    img.verify()
subprocess.run(['exiftool','-q','-overwrite_original','-TagsFromFile',str(raw),
                '-Make','-Model','-DateTimeOriginal','-CreateDate','-SubSecTimeOriginal',str(jpg)],check=True)
shutil.copyfile(jpg,out/'card/PAIR.JPG')
shutil.copyfile(raw,out/'card/PAIR.ARW')
(out/'card/PAIR.XMP').write_text("""<x:xmpmeta xmlns:x="adobe:ns:meta/">
<rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
<rdf:Description xmlns:xmp="http://ns.adobe.com/xap/1.0/" rdf:about="" xmp:Rating="4"/>
</rdf:RDF></x:xmpmeta>
""", encoding="utf-8", newline="\n")
entries = [{'name':p.relative_to(out).as_posix(),'sha256':sha(p),'bytes':p.stat().st_size}
           for p in sorted(out.rglob('*')) if p.is_file()]
assert len(entries)==23 and len({e['sha256'] for e in entries})==21
print(json.dumps({'schema':1,'controls':entries,'reference':labels,
   'cases':{'A02':{'input':['first','card','card'],'reverse':['card','first'],'expected':{'raw':1,'jpeg':1,'xmp':1,'captures':1}},
            'A08':{'input':['variant'],'expected':{'files':3,'exact_repeats':1,'manual_links':True}},
            'edge':{'same_name_distinct':2,'bracket':3,'undated':1}}},indent=2))
