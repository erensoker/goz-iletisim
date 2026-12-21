import json, sys
from PIL import Image, ImageDraw, ImageFont
R=json.load(open(sys.argv[1])); out=sys.argv[2]
import os
# Yazı tipi: GOZ_FONT ortam değişkeniyle değiştirilebilir (Windows: C:\Windows\Fonts\arialbd.ttf)
FB=os.environ.get("GOZ_FONT","/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf")
def font(px): return ImageFont.truetype(FB, max(10,int(px)))
def hexc(h, d=(43,58,74)):
    if not h: return d
    h=h.lstrip('#'); return tuple(int(h[i:i+2],16) for i in (0,2,4))
def fit(d,text,w,h,maxpx):
    px=int(maxpx)
    while px>11:
        f=font(px); bb=d.multiline_textbbox((0,0),text,font=f,align="center")
        if bb[2]-bb[0]<=w and bb[3]-bb[1]<=h: return f
        px=int(px*0.9)
    return font(11)
samples={"predict":["istiyorum","su","bir","ben","çok"],"saved":["Lütfen beni dinleyin, yazacaklarım var.","Bir şey söylemek istiyorum, biraz bekleyin.","Beni yalnız bırakmayın.","Sizi çok seviyorum.","",""]}
subs={"{dwellS}":"1,0","{keyboardDwellS}":"0,9","{speechRate}":"0","{showGazeDot}":"Açık","{gazeSource}":"auto","{learnedCount}":"0","{yer}":"Sol omzumda","{his}":"kaşıntı","{keyboardLayout}":"alfabetik","{ttsProvider}":"OpenAI (doğal)","{openAiVoice}":"marin","{aiEnabled}":"Açık","{aiKeyState}":"girildi","{waDurum}":"Bağlı","{waSohbet}":"Ayşe"}
for sid,items in R.items():
    im=Image.new("RGB",(1366,768),(17,22,28)); d=ImageDraw.Draw(im)
    d.rounded_rectangle([10,10,1366-10-262-10,117],14,fill=(28,36,46))
    hdr="Sol omzumda çok kaşıntı var." if sid!="home" else "Su istiyorum."
    d.text(((1366-282)/2,60),hdr,font=font(44),fill=(255,210,63),anchor="mm")
    d.text((22,98),f"{sid} · Fare modu",font=font(13),fill=(120,140,155))
    d.rounded_rectangle([1366-10-262,10,1356,117],20,fill=(61,90,128)); d.multiline_text((1366-10-131,63),"Tekrar\nsöyle",font=font(30),fill="white",anchor="mm",align="center")
    pi=0; si=0
    for b in items:
        x,y,w,h=b["r"]; t=b["t"]; lab=b["l"]
        for k,v in subs.items(): lab=lab.replace(k,v)
        if t in("spacer","col"): continue
        if t=="keypad":
            groups=["ABCÇD","EFGĞH","IİJKL","MNOÖP","RSŞTU","ÜVYZ",". , ? !","1 2 3"]
            cols=4; g=8; rows=2; cw=(w-g*(cols-1))/cols; ch=(h-g*(rows-1))/rows
            for i,gl in enumerate(groups):
                cx=x+(i%cols)*(cw+g); cy=y+(i//cols)*(ch+g)
                d.rounded_rectangle([cx,cy,cx+cw,cy+ch],18,fill=(43,58,74))
                d.text((cx+cw/2,cy+ch/2),gl,font=fit(d,gl,cw-16,ch-10,min(56,ch*0.42)),fill="white",anchor="mm")
            continue
        if t=="reader":
            d.rounded_rectangle([x,y,x+w,y+h],14,fill=(250,246,232))
            title={"news_read":"Örnek haber başlığı burada büyük yazıyla","wa_chat":"Ayşe"}.get(sid,"")
            body={"news_read":"Haberin ilk paragrafı burada okunur. Ekranın altına bakınca yazı\nyavaşça aşağı kayar, üstüne bakınca yukarı çıkar.\n\nİkinci paragraf...","wa_chat":"Ayşe (14:02): Bugün nasılsın?\nBen (14:05): İyiyim, teşekkür ederim.\nAyşe (14:06): Akşam uğrayacağım."}.get(sid,"")
            d.text((x+24,y+20),title,font=font(34),fill=(20,24,30))
            d.multiline_text((x+24,y+80),body,font=font(28),fill=(40,44,50),spacing=14)
            continue
        if t=="web":
            d.rounded_rectangle([x,y,x+w,y+h],10,fill=(235,235,235))
            d.text((x+w/2,y+h/2),"WhatsApp / YouTube sayfası" ,font=font(30),fill=(90,90,90),anchor="mm"); continue
        if t=="item":
            ex={"news_sources":["BBC Türkçe","NTV","TRT Haber","Hürriyet","AA","CNN Türk","DW Türkçe","Spor"],"wa_home":["Ayşe (2)","Annem","Aile grubu (5)","Mehmet","İş","Ali","Zeynep","Kardeşim"],"yt_results":["Video 1","Video 2","Video 3","Video 4","Video 5","Video 6"],"news_list":["Başlık 1","Başlık 2","Başlık 3","Başlık 4","Başlık 5"],"ai_options":["Bana soğuk su verir misiniz?","Suyum çok soğuk olsun.","Soğuk su içmek istiyorum."]}.get(sid,[])
            k=sum(1 for bb in items[:items.index(b)] if bb["t"]=="item")
            lab=ex[k] if k<len(ex) else ""
        if t=="canvas":
            if b["ll"]: d.text((x+40,y+25),b["ll"],font=font(28),fill=(150,170,190))
            if b["rl"]: d.text((x+w-90,y+25),b["rl"],font=font(28),fill=(150,170,190))
            continue
        if t=="label":
            f=fit(d,lab,w,h,h*0.4); d.multiline_text((x+w/2,y+h/2),lab,font=f,fill="white",anchor="mm",align="center"); continue
        if t=="textbar":
            d.rounded_rectangle([x,y,x+w,y+h],14,fill=(245,245,240)); d.text((x+20,y+h/2),"BANA SU İS|",font=font(h*0.5),fill="black",anchor="lm"); continue
        if t=="predict": lab=samples["predict"][pi]; pi+=1
        if t=="saved": lab=samples["saved"][si]; si+=1
        col=hexc(b["c"]) if b["c"] else ((138,155,176) if b["l"] and t=="button" and b["s"] in("ellipse",) else (43,58,74))
        region = b["c"]=="" and t=="button" and sid.startswith("body")
        if region: col=(138,155,176)
        if t=="saved" and not lab: col=tuple(int(c*0.25) for c in col)
        if b["s"]=="ellipse": d.ellipse([x,y,x+w,y+h],fill=col)
        else: d.rounded_rectangle([x,y,x+w,y+h],min(22,min(w,h)*0.3 if region else min(w,h)*0.2),fill=col)
        if lab:
            f=fit(d,lab,w-12,h-8,min(30,h*0.32) if region else min(h*0.34,w*0.22))
            d.multiline_text((x+w/2,y+h/2),lab,font=f,fill=(20,24,30) if region else hexc(b["tc"],(255,255,255)),anchor="mm",align="center")
    # örnek odak halkası: ilk hedef
    im.save(f"{out}/{sid}.png")
print("ok")
