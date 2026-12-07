Profile Manager for Claude
==========================

Tüm Claude hesaplarınızı tek bilgisayarda yönetin. İstediğiniz hesabı açın, yerel oturumlarınızı koruyun,
yeni bilgisayara taşıyın ve Claude'un gereksiz yere kapladığı alanı boşaltın. Siz onaylamadan hiçbir
değişiklik yapılmaz.

Bu uygulama Anthropic'ten bağımsız olarak geliştirilmiştir ve resmî değildir.


Uygulamayla neler yapabilirsiniz?
---------------------------------
- Profiller: her profilin kendi hesabı, sohbetleri, oturumları ve ayarları olan ayrı bir Claude Desktop
  uygulaması vardır. Profil ekleyebilir, adını veya rengini değiştirebilir ve silebilirsiniz. Her profil
  için masaüstünde ve Başlat menüsünde birer kısayol oluşturulur (“Claude <ad>”).
- Oturumlar: tüm profillerin Code sekmesindeki ve terminaldeki yerel Claude Code oturumlarını listeler.
  Saklama süresi dolduğunda Claude'un yakında sileceği oturumları görebilir, oturumları açabilir, dışa
  aktarabilir veya yedekleyebilirsiniz.
- Yedekleme ve taşıma: profilleri veya tek tek oturumları bir .cpm dosyasına kaydeder. İsterseniz dosyayı
  parolayla koruyabilirsiniz. Yedeği yeni bir profil olarak, mevcut bir profilin içine veya onun yerine
  geri yükleyebilirsiniz. Başka bir bilgisayara taşıma özelliği profillerinizi paketler ve kullanıcı adı
  veya sürücü harfleri farklı olsa bile paketi yeni bilgisayarda açar.
- Temizlik: Claude'un önbelleklerinin, günlüklerinin, eski sürümlerinin ve eski oturumlarının kapladığı
  alanı ölçer. İşaretlediğiniz öğeleri temizleyerek yer açar.
- Sistem denetimi: Claude kurulumunu, kısayolları, yanlış klasöre kaydedilen oturumları ve Claude'un
  yakında sileceği oturumları denetler. Çözüm varsa Düzelt düğmesini sunar. Kopyalanan raporda kişisel
  klasörünüz, e-posta adresleriniz ve kullanıcı adınız yer almaz.


Verileriniz nasıl korunur?
--------------------------
- Uygulama oturum açma belirteçlerinizi veya parolalarınızı asla okumaz. Oturum açma verileri yalnızca bu
  bilgisayara özel tam kopyaya eklenir. Bu kopya için parola zorunludur.
- Ana profilin klasörlerini asla silmez veya taşımaz.
- Silinen profil ve oturumlar geri getirilebilmeleri için 7 gün karantinada tutulur. Temizlik sırasında
  kaldırılan bazı öğeler de karantinaya alınır: silinmiş profillerin kalıntıları, eski başlatıcılar, eski
  yedek klasörleri ve eski oturumlar. Önbellekler, günlükler, geçici dosyalar, Claude Code'un eski
  sürümleri, eski geri alma geçmişi ve eski otomatik yedekler ise hemen silinir. Temizlik ekranında her
  satırda hangi işlemin uygulanacağı belirtilir. Karantinayı süre dolmadan kalıcı olarak boşaltmak için
  geri alınmak üzere saklanan silinmiş öğeleri seçin ve öğe sayısını yazın.
- Bir profil için Claude açıkken o profilin verileri değiştirilmez. Bu durumda yalnızca eski günlük
  dosyaları temizlenebilir. Önce Kapat düğmesiyle Claude'u kapatın.
- Sohbetleriniz çevrimiçi Claude hesabınızda saklanır. Bu bilgisayarda bir kopyasını tutmak için
  Claude'un resmî dışa aktarma özelliğini kullanın.


Gereksinimler
-------------
- Microsoft Store'dan veya bağımsız yükleyiciyle kurulmuş Claude Desktop ve Windows 10 ya da 11. Profil
  eklemeden önce Claude'u bir kez açın.
- Uygulama için yaklaşık 200 MB boş alan ve ayrıca yedekleriniz için yeterli alan.


Başlarken
---------
1. Claude'u kapatın.
2. Profile Manager for Claude uygulamasını başlatın. İlk çalıştırmada profillerinizi bulur, eski
   betiklerle oluşturulan profilleri içe aktarmayı teklif eder ve yedekler için bir klasör önerir.
3. Bir profil ekleyin, kısayolundan açın ve o profilde kullanacağınız hesapla oturum açın.
4. Yedekleme ve taşıma sekmesinde ilk yedeğinizi oluşturun.

Uygulamayı bulunduğu klasörden çalıştırabilir veya Hakkında > Bu bilgisayara yükle yoluyla kendi
kullanıcınız için kurabilirsiniz. Kurulumdan sonra indirdiğiniz dosyayı taşısanız veya silseniz bile
kısayollar çalışır.


Dosyaların saklandığı yerler
----------------------------
- Ayarlar, profil listesi, etkinlik geçmişi ve karantina: %LOCALAPPDATA%\ClaudeProfileManager
- Yedekler: seçtiğiniz klasör. Varsayılan olarak yeterli alanı olan bir sürücüdeki “Claude Backups”
  klasörü kullanılır.
- Her profilin kendi dosyaları Claude'un onları sakladığı yerde kalır.


Yeni bilgisayara taşıma
-----------------------
1. Yeni bilgisayara Claude'u kurun, bir kez açın ve kapatın.
2. Bu uygulamayı kurun.
3. Yedek dosyasını (.cpm) yeni bilgisayara kopyalayın.
4. Dosyayı bu uygulamayla açın. Yedekleme ve taşıma sekmesinde başka bir bilgisayara taşıma seçeneğini,
   ardından paketi açma seçeneğini seçin.
5. Her profilde daha önce kullandığınız hesapla oturum açın.
6. Proje klasörlerinizi de taşıyın veya paketi açarken nerede olduklarını belirtin.
Cowork oturumlarını taşıma işlemi henüz test edilmemiştir.


Lisans
------
Profile Manager for Claude, geliştirici: Philip Droubi - https://github.com/Philip-Droubi
Telif hakkı (C) 2026 Philip Droubi. GNU Genel Kamu Lisansı'nın yalnızca 3. sürümü kapsamında sunulan
özgür ve açık kaynaklı yazılımdır. Ek koşullar (bölüm 7) için LICENSE.txt ve NOTICE.txt dosyalarına
bakın. “Claude”, Anthropic'in ticari markasıdır. Anthropic bu uygulamayı geliştirmemiştir, onaylamaz ve
bu uygulamaya destek vermez.

Kullanım kılavuzunu “İpuçları ve SSS” bölümünde bulabilirsiniz. Hakkında bölümünde silinen
yedek ve oturumları 7 gün içinde geri getirebilirsiniz.
