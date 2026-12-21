import sys
from PIL import Image, ImageDraw
S=256
im=Image.new("RGBA",(S,S),(0,0,0,0)); d=ImageDraw.Draw(im)
d.rounded_rectangle([8,8,S-8,S-8],radius=48,fill=(17,22,28,255))
d.ellipse([28,78,S-28,S-78],fill=(255,255,255,255))
d.ellipse([88,88,S-88,S-88],fill=(46,125,50,255))
d.ellipse([108,108,S-108,S-108],fill=(10,10,10,255))
d.ellipse([112,104,128,120],fill=(255,255,255,220))
im.save(sys.argv[1],sizes=[(16,16),(32,32),(48,48),(256,256)])
