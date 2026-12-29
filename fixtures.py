from zipfile import ZipFile
from PIL import Image
import base64,io,textwrap
for n in [0,1,5,60,600,99]:
 with ZipFile(str(n)+'.3mf','w') as z:
  z.writestr('3D/3dmodel.model',f'<model><!--{n}--></model>')
  if n:z.writestr('Metadata/plate_1.gcode',f'; estimated printing time (normal mode) = {n}m\nG1 X1\n')
b=io.BytesIO()
Image.new('RGBA',(128,64),(30,80,128,175)).save(b,'PNG')
s=base64.b64encode(b.getvalue()).decode()
open('sample.gcode','w').write(f'; thumbnail begin 128x64 {len(s)}\n; '+'\n; '.join(textwrap.wrap(s,76))+'\n; thumbnail end\n')
open('empty.gcode','w').write('G1 X1\n')
