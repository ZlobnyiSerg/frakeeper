"""Add an independent exposure bracket in Sony's 0, -1, +1 order and a flat control."""
from pathlib import Path
import subprocess, json, hashlib, sys
from PIL import Image
root=Path(sys.argv[1])
# Only generated controls are used here.
src=root/'controls'/'edge'/'BRACKET2.JPG'
target=root/'sequences'
target.mkdir(exist_ok=False)
seqs=[]
for label,minute,evs in [('LADDER',48,[0,-1,1]),('FLAT',51,[0,0,0])]:
    for j,ev in enumerate(evs):
        p=target/(label+str(j+1)+'.JPG')
        with Image.open(src) as chart:
            chart.point(lambda x:round(18+x*.42*2**ev)).save(p,quality=96,subsampling=0)
        shutter={0:125,-1:250,1:62.5}[ev]
        subprocess.run(['exiftool','-overwrite_original','-q','-Make=Test','-Model=FocusTarget',
            '-DateTimeOriginal=2023:08:12 00:%02d:00'%minute,'-OffsetTimeOriginal=+03:00',
            f'-SubSecTimeOriginal={100+200*j}','-ISO=100','-FNumber=4',
            f'-ExposureTime={1/shutter}',f'-ExposureCompensation={ev}',str(p)],check=True)
        seqs.append({'name':p.name,'sha256':hashlib.sha256(p.read_bytes()).hexdigest(),'ev':ev})
print(json.dumps(seqs,indent=2))
