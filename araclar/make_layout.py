import json, sys
def B(label, **kw):
    d={"label":label}; d.update(kw); return d
def row(h, *btns): return {"h":h, "buttons":list(btns)}
NAV=row(0.8, B("Geri",action="back",color="#37474F"), B("Ana ekran",action="home",color="#37474F"))

home={"id":"home","title":"Ana ekran","rows":[
  row(1, B("Bakıcıyı\nçağır",action="alarm",color="#C62828",dwell=1.5),
         B("İhtiyaçlar",goto="needs",color="#1565C0"),
         B("Ağrı\nharitası",goto="body_front",color="#AD1457")),
  row(1, B("Klavye",goto="keyboard",color="#6A1B9A"),
         B("Kayıtlı\ncümlelerim",goto="saved",color="#00838F"),
         B("Duraklat",action="pause",color="#455A64")),
  row(1, B("Haberler",goto="news_sources",color="#283593"),
         B("WhatsApp",goto="wa_home",color="#1B7F4B"),
         B("YouTube",goto="yt_home",color="#B71C1C")),
  row(1, B("Notlarım",goto="notes_home",color="#6D4C41"),
         B("Aktiviteler\n(TV, radyo)",goto="activities",color="#E65100"),
         B("Kur'an-ı\nKerim",goto="quran",color="#2E7D32")),
  row(0.4, {"type":"spacer","w":5}, B("Ayarlar",goto="settings",color="#263238",dwell=2)),
]}

needs_items=[("Su istiyorum","#1565C0"),("Pozisyonumu\ndeğiştirin","#1565C0"),("Tuvalete\nihtiyacım var","#1565C0"),
 ("Üşüyorum","#0277BD"),("Sıcakladım","#0277BD"),("Balgamım var,\naspirasyon lazım","#0277BD"),
 ("Nefes almakta\nzorlanıyorum","#B71C1C"),("Yorgunum,\ndinlenmek istiyorum","#00695C"),("Teşekkür\nederim","#00695C")]
rows=[]
for i in range(0,9,3):
    rows.append(row(1,*[B(t,speak=t.replace("\n"," "),color=c) for t,c in needs_items[i:i+3]]))
rows.append(NAV)
needs={"id":"needs","title":"İhtiyaçlar","rows":rows}

def R(label, loc, box, shape="rect"):
    return {"label":label,"setVar":"yer","value":loc,"box":box,"shape":shape,"then":"pain_type"}
front_regions=[
 R("Baş","Başımda",[0.43,0.00,0.14,0.15],"ellipse"),
 R("Boyun","Boynumda",[0.445,0.155,0.11,0.09]),
 R("Sağ\nomuz","Sağ omzumda",[0.32,0.255,0.105,0.11]),
 R("Sol\nomuz","Sol omzumda",[0.575,0.255,0.105,0.11]),
 R("Göğüs","Göğsümde",[0.435,0.255,0.13,0.145]),
 R("Karın","Karnımda",[0.435,0.405,0.13,0.125]),
 R("Kasık","Kasığımda",[0.435,0.535,0.13,0.085]),
 R("Sağ\nkol","Sağ kolumda",[0.19,0.32,0.12,0.20]),
 R("Sol\nkol","Sol kolumda",[0.69,0.32,0.12,0.20]),
 R("Sağ\nel","Sağ elimde",[0.05,0.47,0.13,0.15],"ellipse"),
 R("Sol\nel","Sol elimde",[0.82,0.47,0.13,0.15],"ellipse"),
 R("Sağ\nbacak","Sağ bacağımda",[0.36,0.63,0.115,0.23]),
 R("Sol\nbacak","Sol bacağımda",[0.525,0.63,0.115,0.23]),
 R("Sağ\nayak","Sağ ayağımda",[0.30,0.87,0.15,0.13],"ellipse"),
 R("Sol\nayak","Sol ayağımda",[0.55,0.87,0.15,0.13],"ellipse"),
]
# arka görünüm: hastanın solu ekranın solunda
back_regions=[
 R("Başın\narkası","Başımın arkasında",[0.43,0.00,0.14,0.15],"ellipse"),
 R("Ense","Ensemde",[0.445,0.155,0.11,0.09]),
 R("Sol\nomuz","Sol omzumda",[0.32,0.255,0.105,0.11]),
 R("Sağ\nomuz","Sağ omzumda",[0.575,0.255,0.105,0.11]),
 R("Sırt","Sırtımda",[0.435,0.255,0.13,0.145]),
 R("Bel","Belimde",[0.435,0.405,0.13,0.11]),
 R("Kuyruk\nsokumu","Kuyruk sokumumda",[0.435,0.52,0.13,0.10]),
 R("Sol\nkol","Sol kolumda",[0.19,0.32,0.12,0.20]),
 R("Sağ\nkol","Sağ kolumda",[0.69,0.32,0.12,0.20]),
 R("Sol\nel","Sol elimde",[0.05,0.47,0.13,0.15],"ellipse"),
 R("Sağ\nel","Sağ elimde",[0.82,0.47,0.13,0.15],"ellipse"),
 R("Sol\nbacak","Sol bacağımın arkasında",[0.36,0.63,0.115,0.23]),
 R("Sağ\nbacak","Sağ bacağımın arkasında",[0.525,0.63,0.115,0.23]),
 R("Sol\ntopuk","Sol topuğumda",[0.30,0.87,0.15,0.13],"ellipse"),
 R("Sağ\ntopuk","Sağ topuğumda",[0.55,0.87,0.15,0.13],"ellipse"),
]
body_front={"id":"body_front","title":"Ağrı haritası · ön","rows":[
  row(5.5, {"type":"canvas","aspect":2.3,"leftLabel":"SAĞ","rightLabel":"SOL","regions":front_regions}),
  row(0.6, B("Ana ekran",action="home",color="#37474F"), B("Arkamı göster",action="goto",target="body_back",color="#5D4037",w=1.4)),
]}
body_back={"id":"body_back","title":"Ağrı haritası · arka","rows":[
  row(5.5, {"type":"canvas","aspect":2.3,"leftLabel":"SOL","rightLabel":"SAĞ","regions":back_regions}),
  row(0.6, B("Ana ekran",action="home",color="#37474F"), B("Önümü göster",action="goto",target="body_front",color="#5D4037",w=1.4)),
]}
sens=[("Ağrı","ağrı"),("Kaşıntı","kaşıntı"),("Uyuşma","uyuşma"),("Yanma","yanma"),("Kramp","kramp"),("Baskı /\nsıkışma","sıkışma")]
pain_type={"id":"pain_type","title":"Ne hissediyorsunuz?","rows":[
  row(0.5, {"type":"label","label":"{yer} ne var?"}),
  row(1,*[B(l,setVar="his",value=v,action="goto",target="pain_level",color="#AD1457") for l,v in sens[:3]]),
  row(1,*[B(l,setVar="his",value=v,action="goto",target="pain_level",color="#AD1457") for l,v in sens[3:]]),
  NAV]}
pain_level={"id":"pain_level","title":"Ne kadar?","rows":[
  row(0.5, {"type":"label","label":"{yer} {his}: ne kadar?"}),
  row(2, B("Hafif",setVar="siddet",value="hafif",speak="{yer} {siddet} {his} var.",then="home",color="#F9A825",textColor="#1A1A1A"),
         B("Orta",setVar="siddet",value="orta derecede",speak="{yer} {siddet} {his} var.",then="home",color="#EF6C00"),
         B("Çok",setVar="siddet",value="çok",speak="{yer} {siddet} {his} var.",then="home",color="#C62828")),
  NAV]}

def kbd(id,title,buf,bottom,extra=None):
    rows=[]
    if extra: rows.append(extra)
    rows+= [row(1, {"type":"textbar"}),
            row(0.9, *[{"type":"predict","index":i,"color":"#00695C"} for i in range(5)]),
            row(3.2, {"type":"keypad","color":"#4527A0"}),
            row(1, *bottom)]
    return {"id":id,"title":title,"keyboard":True,"textBuffer":buf,"rows":rows}
SIL=B("Sil",action="backspace",color="#6D4C41")
TEM=B("Temizle",action="clear",color="#5D4037")
BOS=B("BOŞLUK",action="space",color="#3D5A80",w=1.5)
CY=B("Cümle\nyap",action="aiSentence",color="#00897B")
keyboard=kbd("keyboard","Klavye","main",[B("Ana\nekran",action="home",color="#37474F"), B("Kaydet",action="save",color="#00838F"),
    TEM, SIL, BOS, CY, B("KONUŞ",action="speakText",color="#2E7D32",w=1.4)])
wa_compose=kbd("wa_compose","WhatsApp mesajı","wa",[B("Sohbete\ndön",action="back",color="#37474F"), TEM, SIL, BOS, CY,
    B("GÖNDER",action="waSend",color="#1B7F4B",w=1.4,dwell=1.3,repeat=False)],
    extra=row(0.45, {"type":"label","label":"Kime: {waSohbet}","textColor":"#9CCC65"}))
yt_search=kbd("yt_search","YouTube araması","yt",[B("Geri",action="back",color="#37474F"), TEM, SIL, BOS,
    B("ARA",action="ytSearch",color="#B71C1C",w=1.4)])
yt_newlist=kbd("yt_newlist","Yeni liste adı","ytlist",[B("Geri",action="back",color="#37474F"), TEM, SIL, BOS,
    B("OLUŞTUR",action="ytListCreate",color="#2E7D32",w=1.4,repeat=False)],
    extra=row(0.45, {"type":"label","label":"Yeni listenin adını yazın","textColor":"#EF9A9A"}))
yt_newlist["webApp"]="youtube"
# not yazma: uzun metin için çok satırlı yazı alanı
note_edit={"id":"note_edit","title":"Not yaz","keyboard":True,"textBuffer":"note","rows":[
  row(2.0, {"type":"textarea"}),
  row(0.9, *[{"type":"predict","index":i,"color":"#00695C"} for i in range(5)]),
  row(3.0, {"type":"keypad","color":"#4527A0"}),
  row(1, B("Notlar",action="back",color="#37474F"), B("Temizle",action="clear",color="#5D4037",dwell=2.5,repeat=False), SIL, BOS,
         B("Yeni\nsatır",action="key",target="\n",color="#3D5A80",repeat=False),
         B("KAYDET",action="noteSave",color="#2E7D32",w=1.4,repeat=False))]}
yt_search["webApp"]="youtube"
wa_compose["webApp"]="whatsapp"
HOME=B("Ana ekran",action="home",color="#37474F")
def items(lst,n,cols,color):
    out=[]; r=[]
    for i in range(n):
        r.append({"type":"item","list":lst,"index":i,"color":color})
        if len(r)==cols: out.append(row(1,*r)); r=[]
    if r: out.append(row(1,*r))
    return out
def pg(lst,d,label): return B(label,action="page",target=lst,delta=d,color="#37474F")
news_sources={"id":"news_sources","title":"Haberler · kaynak","rows":[
  row(0.4, {"type":"label","label":"Hangi kaynaktan okumak istersiniz?"}),
  *items("sources",9,3,"#283593"),
  row(0.9, pg("sources",-1,"Önceki"), HOME, pg("sources",1,"Sonraki"))]}
news_list={"id":"news_list","title":"Haberler · {kaynak}","rows":[
  *items("headlines",5,1,"#303F9F"),
  row(0.9, pg("headlines",-1,"Önceki"), B("Kaynaklar",action="back",color="#37474F"), HOME, pg("headlines",1,"Sonraki"))]}
def col(*btns,w=1): return {"type":"col","w":w,"buttons":list(btns)}
def cb(label,**kw): d=B(label,**kw); d.setdefault("color","#37474F"); return d
news_read={"id":"news_read","title":"Haber","rows":[
  row(1, {"type":"reader","w":3.2}, col(
     cb("Sesli oku",action="readAloud",color="#2E7D32"), cb("Sustur",action="stopSpeech"),
     cb("Özetle",action="summarize",color="#00897B"), cb("Yukarı",action="scroll",delta=-0.8), cb("Aşağı",action="scroll",delta=0.8),
     cb("Başlıklar",action="back"), cb("Ana ekran",action="home")))]}
wa_home={"id":"wa_home","title":"WhatsApp","webApp":"whatsapp","rows":[
  row(0.4, {"type":"label","label":"WhatsApp: {waDurum}","textColor":"#9CCC65"}),
  *items("waChats",8,2,"#1B7F4B"),
  row(0.9, pg("waChats",-1,"Önceki"), pg("waChats",1,"Sonraki"), B("Daha fazla\nsohbet",action="waScroll",delta=700,color="#37474F"),
     B("Yenile",action="waRefresh",color="#37474F"), B("Sayfayı\ngöster",goto="wa_page",color="#37474F"), HOME)]}
wa_chat={"id":"wa_chat","title":"WhatsApp · {waSohbet}","webApp":"whatsapp","rows":[
  row(1, {"type":"reader","w":3.2}, col(
     cb("Yanıt yaz",goto="wa_compose",color="#1B7F4B"), cb("Sesli oku",action="waReadAloud",color="#2E7D32"),
     cb("Eski\nmesajlar",action="waOlder",repeat=False), cb("Yukarı",action="scroll",delta=-0.8), cb("Aşağı",action="scroll",delta=0.8),
     cb("Sohbetler",action="back"), cb("Ana ekran",action="home")))]}
wa_page={"id":"wa_page","title":"WhatsApp sayfası","webApp":"whatsapp","rows":[
  row(0.4, {"type":"label","label":"{waDurum}","textColor":"#9CCC65"}),
  row(4, {"type":"web","w":4}, col(cb("Sohbetler",action="back"), cb("Ana ekran",action="home")))]}
# video kapakları: 3 x 2, yanlış video açılmasın diye daha uzun bakış (dwell 2)
def vitems(lst,n=6,cols=3):
    out=[]; r=[]
    for i in range(n):
        r.append({"type":"item","list":lst,"index":i,"color":"#1E2328","dwell":2,"repeat":False})
        if len(r)==cols: out.append(row(1,*r)); r=[]
    if r: out.append(row(1,*r))
    return out
yt_home={"id":"yt_home","title":"YouTube · size önerilenler","webApp":"youtube","rows":[
  *vitems("ytHome"),
  row(0.8, pg("ytHome",-1,"Önceki"), B("Ara",goto="yt_search",color="#B71C1C"), B("Listelerim",action="ytLists",color="#8E1B1B"),
     B("Yenile",action="ytHome",color="#37474F",repeat=False), HOME, pg("ytHome",1,"Sonraki"))]}
yt_results={"id":"yt_results","title":"YouTube · sonuçlar","webApp":"youtube","rows":[
  *vitems("ytResults"),
  row(0.8, pg("ytResults",-1,"Önceki"), B("Yeni arama",action="back",color="#37474F"), B("YouTube\nana sayfa",goto="yt_home",color="#8E1B1B"),
     HOME, pg("ytResults",1,"Sonraki"))]}
yt_watch={"id":"yt_watch","title":"YouTube","webApp":"youtube","rows":[
  row(1, {"type":"web","w":3.2},
     col(cb("Oynat / Durdur",action="yt",target="cmdToggle",color="#B71C1C",repeat=False), cb("Ses +",action="yt",target="cmdVolUp"),
         cb("Ses −",action="yt",target="cmdVolDown"), cb("Geri sar",action="yt",target="cmdBack"), cb("İleri sar",action="yt",target="cmdForward"),w=0.5),
     col(cb("Sonraki\nvideo",action="ytNext",color="#8E1B1B",repeat=False), cb("Listeye\nekle",action="ytAddTo",color="#2E7D32",repeat=False),
         cb("Geri",action="back"), cb("Ana ekran",action="home"),w=0.5))]}
yt_playlists={"id":"yt_playlists","title":"YouTube · listelerim","webApp":"youtube","rows":[
  row(0.4, {"type":"label","label":"Programda oluşturduğunuz listeler ve YouTube hesabınızdaki listeler","textColor":"#EF9A9A"}),
  *items("ytLists",6,2,"#8E1B1B"),
  row(0.9, pg("ytLists",-1,"Önceki"), B("Yeni liste",goto="yt_newlist",color="#2E7D32"), B("Geri",action="back",color="#37474F"), HOME, pg("ytLists",1,"Sonraki"))]}
yt_list={"id":"yt_list","title":"Liste · {ytListe}","webApp":"youtube","rows":[
  *vitems("ytListVideos"),
  row(0.8, pg("ytListVideos",-1,"Önceki"), B("Tümünü\noynat",action="ytPlayAll",color="#B71C1C",repeat=False),
     B("Listeyi\nsil",action="ytListDelete",color="#8E2424",dwell=3,repeat=False), B("Geri",action="back",color="#37474F"), HOME,
     pg("ytListVideos",1,"Sonraki"))]}
yt_addto={"id":"yt_addto","title":"Hangi listeye eklensin?","webApp":"youtube","rows":[
  row(0.45, {"type":"label","label":"{ytVideo}","textColor":"#EF9A9A"}),
  *items("ytAddTo",6,2,"#2E7D32"),
  row(0.9, pg("ytAddTo",-1,"Önceki"), B("Yeni liste",goto="yt_newlist",color="#2E7D32"), B("Videoya dön",action="back",color="#37474F"), pg("ytAddTo",1,"Sonraki"))]}
# notlar
notes_home={"id":"notes_home","title":"Notlarım","rows":[
  *items("notes",4,1,"#4E342E"),
  row(0.9, pg("notes",-1,"Önceki"), B("Yeni not",action="noteNew",color="#2E7D32",w=1.3), HOME, pg("notes",1,"Sonraki"))]}
note_view={"id":"note_view","title":"Not · {notTarih}","rows":[
  row(1, {"type":"reader","w":3.2}, col(
     cb("Sesli oku",action="readAloud",color="#2E7D32"), cb("Sustur",action="stopSpeech"),
     cb("Düzenle",action="noteEdit",color="#6D4C41"), cb("Yukarı",action="scroll",delta=-0.8), cb("Aşağı",action="scroll",delta=0.8),
     cb("Notu sil",action="noteDelete",color="#8E2424",dwell=3,repeat=False), cb("Notlar",action="back"), cb("Ana ekran",action="home")))]}
# aktiviteler: canlı TV / radyo (aktiviteler.json) ve Kur'an-ı Kerim
activities={"id":"activities","title":"Aktiviteler","rows":[
  row(0.4, {"type":"label","label":"Ne izlemek ya da dinlemek istersiniz?"}),
  *items("channels",6,3,"#E65100"),
  row(1, B("Kur'an-ı Kerim",goto="quran",color="#2E7D32"), B("YouTube",goto="yt_home",color="#B71C1C"), B("Haberler",goto="news_sources",color="#283593")),
  row(0.9, pg("channels",-1,"Önceki"), HOME, pg("channels",1,"Sonraki"))]}
quran={"id":"quran","title":"Kur'an-ı Kerim","rows":[
  row(0.8, {"type":"label","label":"Okuyan: {kari}\nSeçilen sûreden başlar, sırayla devam eder","w":2.6},
     B("Okuyanı\ndeğiştir",action="quranReciter",color="#37474F",repeat=False,w=1.4)),
  *items("surahs",20,5,"#1B5E20"),
  row(0.9, pg("surahs",-1,"Önceki"), B("Yâsîn-i Şerîf",action="quranPlay",target="36",color="#2E7D32"), HOME, pg("surahs",1,"Sonraki"))]}
media_watch={"id":"media_watch","title":"{medya}","webApp":"media","rows":[
  row(1, {"type":"web","w":3.4}, col(
     cb("Oynat / Durdur",action="media",target="toggle",color="#E65100",repeat=False),
     cb("Ses +",action="media",target="volUp"), cb("Ses −",action="media",target="volDown"),
     cb("Önceki",action="media",target="prev",repeat=False), cb("Sonraki",action="media",target="next",repeat=False),
     cb("Geri",action="back"), cb("Ana ekran",action="home")))]}
yt_page={"id":"yt_page","title":"YouTube sayfası","webApp":"youtube","rows":[
  row(1, {"type":"web","w":4}, col(cb("Geri",action="back"), cb("Giriş yap\n(bakıcı)",action="ytLogin",color="#8E1B1B",dwell=2), cb("Ana ekran",action="home")))]}
ai_options={"id":"ai_options","title":"Cümle önerileri","rows":[
  row(0.45, {"type":"label","label":"Hangisini kullanmak istersiniz?"}),
  *items("aiOptions",3,1,"#00695C"),
  row(0.8, B("Geri",action="back",color="#37474F"))]}
saved={"id":"saved","title":"Kayıtlı cümlelerim","rows":[
  row(1, {"type":"saved","index":0,"color":"#00838F"}, {"type":"saved","index":1,"color":"#00838F"}),
  row(1, {"type":"saved","index":2,"color":"#00838F"}, {"type":"saved","index":3,"color":"#00838F"}),
  row(1, {"type":"saved","index":4,"color":"#00838F"}, {"type":"saved","index":5,"color":"#00838F"}),
  row(0.8, B("Önceki",action="savedPage",delta=-1,color="#37474F"), B("Ana ekran",action="home",color="#37474F"), B("Sonraki",action="savedPage",delta=1,color="#37474F")),
]}
def adj(label,key,step):
    return row(1, {"type":"label","label":label,"w":2.2},
        B("−",action="adjust",target=key,delta=-step,color="#37474F"),
        B("+",action="adjust",target=key,delta=step,color="#37474F"))
settings={"id":"settings","title":"Ayarlar","rows":[
  adj("Bakma süresi: {dwellS} sn","dwellMs",100),
  adj("Klavye bakma süresi: {keyboardDwellS} sn","keyboardDwellMs",100),
  adj("Konuşma hızı: {speechRate}","speechRate",1),
  adj("Ses seviyesi: %{speechVolume}","speechVolume",10),
  adj("Yazı boyutu: {fontScale}","fontScale",0.1),
  row(1, B("Bakış noktası:\n{showGazeDot}",action="adjust",target="showGazeDot",color="#37474F"),
         B("Sesi dene",action="testVoice",color="#37474F"),
         B("Bakış kaynağı:\n{gazeSource}",action="adjust",target="gazeSource",color="#37474F",dwell=1.5),
         B("Klavye düzeni:\n{keyboardLayout}",action="cycle",target="keyboardLayout",color="#37474F",repeat=False)),
  row(1, B("Geri",action="back",color="#455A64"),
         B("Ses, yapay zekâ\nve hesaplar",goto="settings_ai",color="#00695C"),
         B("Öğrenilen kelimeleri\nsıfırla ({learnedCount})",action="resetLearning",color="#8E2424",dwell=2.5,repeat=False),
         B("Programı\nkapat",action="exit",color="#8E2424",dwell=2.5)),
]}
settings_ai={"id":"settings_ai","title":"Ses, yapay zekâ ve hesaplar","rows":[
  row(1, B("Konuşma sesi:\n{ttsProvider}",action="adjust",target="ttsProvider",color="#37474F",dwell=1.5,repeat=False),
         B("OpenAI sesi:\n{openAiVoice}",action="cycle",target="openAiVoice",color="#37474F",repeat=False),
         B("Sesi dene",action="testVoice",color="#37474F")),
  row(1, B("Yapay zekâ:\n{aiEnabled}",action="adjust",target="aiEnabled",color="#37474F",dwell=1.5,repeat=False),
         B("Anahtar: {aiKeyState}\n(bakıcı girer)",action="aiKey",color="#5D4037",dwell=2.5),
         B("Cümle seslerini\nhazırla",action="prepareVoices",color="#00695C",dwell=1.5)),
  row(1, B("YouTube'a giriş\n(bakıcı)",action="ytLogin",color="#8E1B1B",dwell=2),
         B("WhatsApp'ı bağla\n(sayfayı göster)",goto="wa_page",color="#1B7F4B",dwell=2)),
  row(0.5, {"type":"label","label":"OpenAI sesi internet ister; yoksa Windows sesi konuşur. Hazırlanan sesler internetsiz de çalar.","textColor":"#90A4AE"}),
  row(0.9, B("Geri",action="back",color="#455A64"), B("Ana ekran",action="home",color="#455A64"))]}
layout={
 "_aciklama":"Ekranlar burada tanımlı. Değiştirdikten sonra programda F5'e basın.",
 "start":"home","background":"#11161C","buttonColor":"#2B3A4A","textColor":"#FFFFFF","highlightColor":"#FFD23F","gap":10,
 "screens":[home,needs,body_front,body_back,pain_type,pain_level,keyboard,saved,settings,settings_ai,
   news_sources,news_list,news_read,wa_home,wa_chat,wa_compose,wa_page,yt_home,yt_search,yt_results,yt_watch,yt_page,
   yt_playlists,yt_list,yt_addto,yt_newlist,notes_home,note_view,note_edit,activities,quran,media_watch,ai_options]}
open(sys.argv[1],"w",encoding="utf-8").write(json.dumps(layout,ensure_ascii=False,indent=1)+"\n")
