# Draws icon.ico. Only needed if you want to change the icon: pip install pillow, then run it in this folder.
from PIL import Image,ImageDraw
def draw(n):
    S=n*8; im=Image.new('RGBA',(S,S)); d=ImageDraw.Draw(im); u=S/64
    d.rounded_rectangle([1*u,1*u,63*u,63*u],12*u,fill=(20,16,24,255),outline=(255,70,45,255),width=int(3*u))
    for y,x in ((18,42),(32,22),(46,36)):
        d.rounded_rectangle([12*u,(y-2.5)*u,52*u,(y+2.5)*u],2.5*u,fill=(90,84,98,255)); d.rounded_rectangle([12*u,(y-2.5)*u,x*u,(y+2.5)*u],2.5*u,fill=(255,160,30,255)); d.ellipse([(x-5.5)*u,(y-5.5)*u,(x+5.5)*u,(y+5.5)*u],fill=(255,255,255,255))
    return im.resize((n,n),Image.LANCZOS)
z=[16,24,32,48,64,128,256]; I=[draw(n) for n in z]; I[-1].save('icon.ico',sizes=[(n,n) for n in z],append_images=I[:-1])
