// Taken from src/Languages. The order of the texts: Cut, Copy, Duplicate layer, Rename, Delete layer, Bring to front, Send to back, Group layers, Lock, Ctrl, Shift, Del, Layers.
const languages = [
  {"code":"en","name":"English","texts":["Cut","Copy","Duplicate layer","Rename","Delete layer","Bring to front","Send to back","Group layers","Lock","Ctrl","Shift","Del","Layers"]},
  {"code":"ar","name":"العربية","texts":["قص","نسخ","تكرار الطبقة","إعادة تسمية","حذف الطبقة","إحضار إلى المقدمة","إرسال إلى الخلفية","تجميع الطبقات","قفل","Ctrl","Shift","Del","الطبقات"]},
  {"code":"de","name":"Deutsch","texts":["Ausschneiden","Kopieren","Ebene duplizieren","Umbenennen","Ebene löschen","In den Vordergrund","In den Hintergrund","Ebenen gruppieren","Sperren","Strg","Umschalt","Entf","Ebenen"]},
  {"code":"es","name":"Español","texts":["Cortar","Copiar","Duplicar capa","Cambiar nombre","Eliminar capa","Traer al frente","Enviar al fondo","Agrupar capas","Bloquear","Ctrl","Mayús","Supr","Capas"]},
  {"code":"fa","name":"فارسی","texts":["برش و انتقال","کپی","تکثیر لایه","تغییر نام","حذف لایه","آوردن به جلوی همه","بردن به پشت همه","گروه کردن لایه‌ها","قفل","Ctrl","Shift","Del","لایه‌ها"]},
  {"code":"fr","name":"Français","texts":["Couper","Copier","Dupliquer le calque","Renommer","Supprimer le calque","Mettre au premier plan","Mettre à l’arrière-plan","Grouper les calques","Verrouiller","Ctrl","Maj","Suppr","Calques"]},
  {"code":"hi","name":"हिन्दी","texts":["काटें","कॉपी करें","परत की प्रतिलिपि बनाएँ","नाम बदलें","परत हटाएँ","सबसे आगे लाएँ","सबसे पीछे भेजें","परतों का समूह बनाएँ","लॉक करें","Ctrl","Shift","Del","परतें"]},
  {"code":"it","name":"Italiano","texts":["Taglia","Copia","Duplica livello","Rinomina","Elimina livello","Porta in primo piano","Porta in secondo piano","Raggruppa i livelli","Blocca","Ctrl","Maiusc","Canc","Livelli"]},
  {"code":"ja","name":"日本語","texts":["切り取り","コピー","レイヤーを複製","名前の変更","レイヤーを削除","最前面へ移動","最背面へ移動","レイヤーをグループ化","ロック","Ctrl","Shift","Del","レイヤー"]},
  {"code":"ko","name":"한국어","texts":["잘라내기","복사","레이어 복제","이름 바꾸기","레이어 삭제","맨 앞으로 가져오기","맨 뒤로 보내기","레이어 그룹으로 묶기","잠금","Ctrl","Shift","Del","레이어"]},
  {"code":"pt","name":"Português (Brasil)","texts":["Recortar","Copiar","Duplicar camada","Renomear","Excluir camada","Trazer para a frente","Enviar para trás","Agrupar camadas","Bloquear","Ctrl","Shift","Del","Camadas"]},
  {"code":"ru","name":"Русский","texts":["Вырезать","Копировать","Дублировать слой","Переименовать","Удалить слой","На передний план","На задний план","Сгруппировать слои","Заблокировать","Ctrl","Shift","Del","Слои"]},
  {"code":"tr","name":"Türkçe","texts":["Kes","Kopyala","Katmanı çoğalt","Yeniden adlandır","Katmanı sil","En öne getir","En arkaya gönder","Katmanları gruplandır","Kilitle","Ctrl","Shift","Del","Katmanlar"]},
  {"code":"zh","name":"简体中文","texts":["剪切","复制","复制图层","重命名","删除图层","置于顶层","置于底层","图层编组","锁定","Ctrl","Shift","Del","图层"]}
];
