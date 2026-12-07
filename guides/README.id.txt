Profile Manager for Claude
==========================

Kelola semua akun Claude di satu komputer. Buka akun yang tepat, lindungi sesi lokal, pindahkan sesi ke
PC baru, dan kosongkan ruang yang terpakai sia-sia oleh Claude. Perubahan hanya dilakukan setelah Anda
mengonfirmasinya.

Aplikasi tidak resmi ini dikembangkan secara independen dari Anthropic.


Fungsi aplikasi
---------------
- Profil: setiap profil menjalankan Claude Desktop secara terpisah dengan akun, percakapan, sesi, dan
  pengaturannya sendiri. Anda dapat menambah profil, mengganti nama atau warnanya, serta menghapusnya.
  Setiap profil memiliki pintasan di desktop dan menu Mulai (“Claude <nama>”).
- Sesi: lihat sesi lokal Claude Code dari semua profil, baik dari tab Code maupun terminal. Anda dapat
  melihat sesi yang akan segera dihapus Claude karena masa simpannya berakhir, membuka sesi,
  mengekspornya, atau mencadangkannya.
- Cadangan & transfer: simpan profil atau sesi tertentu dalam satu berkas .cpm yang dapat
  dilindungi kata sandi. Anda dapat memulihkan cadangan sebagai profil baru, menambahkannya ke profil
  yang ada, atau mengganti profil dengan cadangan. Fitur pemindahan ke PC lain mengemas profil lalu
  mengekstraknya di PC baru, meskipun nama pengguna atau huruf kandarnya berbeda.
- Pembersihan: periksa ruang yang digunakan tembolok, log, versi lama, dan sesi lama Claude. Aplikasi
  mengosongkan ruang dari item yang Anda centang.
- Pemeriksaan kondisi: periksa instalasi Claude, pintasan, sesi yang tersimpan di folder yang salah, dan
  sesi yang akan segera dihapus Claude. Tombol Perbaiki tersedia jika ada perbaikan yang dapat dilakukan.
  Laporan yang disalin tidak menyertakan folder pengguna, alamat email, atau nama pengguna Anda.


Perlindungan data
-----------------
- Aplikasi tidak pernah membaca token masuk atau kata sandi. Data masuk hanya disertakan dalam salinan
  lengkap untuk PC ini, yang wajib dilindungi kata sandi.
- Folder profil utama tidak pernah dihapus atau dipindahkan.
- Profil dan sesi yang dihapus masuk karantina selama 7 hari agar dapat dipulihkan. Hal yang sama berlaku
  untuk sisa profil yang telah dihapus, peluncur lama, folder cadangan lama, dan sesi lama yang
  dibersihkan. Tembolok, log, berkas sementara, versi lama Claude Code, riwayat pembatalan lama, dan
  cadangan otomatis lama langsung dihapus. Setiap baris pada halaman pembersihan menjelaskan tindakan
  yang akan dilakukan. Untuk mengosongkan karantina secara permanen sebelum waktunya, pilih item terhapus
  yang disimpan untuk pemulihan, lalu ketik jumlah itemnya.
- Selama Claude masih terbuka untuk suatu profil, data profil itu tidak diubah. Hanya berkas log lama
  yang dapat dibersihkan. Tutup Claude terlebih dahulu menggunakan tombol Tutup.
- Percakapan Anda tersimpan secara daring di akun Claude. Untuk menyimpan salinannya di PC ini, gunakan
  fitur ekspor resmi Claude.


Persyaratan
-----------
- Windows 10 atau 11 dengan Claude Desktop dari Microsoft Store atau penginstal mandiri. Buka Claude
  sekali sebelum menambah profil.
- Sekitar 200 MB ruang kosong untuk aplikasi, ditambah ruang untuk cadangan.


Memulai
-------
1. Tutup Claude.
2. Jalankan Profile Manager for Claude. Saat pertama dijalankan, aplikasi mencari profil yang ada,
   menawarkan untuk mengimpor profil dari skrip lama, dan menyarankan folder cadangan.
3. Tambah profil, buka lewat pintasannya, lalu masuk dengan akun yang akan digunakan oleh profil
   tersebut.
4. Buat cadangan pertama pada tab Cadangan & transfer.

Anda dapat menjalankan aplikasi dari foldernya atau menginstalnya untuk pengguna Anda melalui Tentang >
Instal di PC ini. Setelah aplikasi diinstal, pintasannya tetap berfungsi meskipun berkas unduhan
dipindahkan atau dihapus.


Lokasi penyimpanan
------------------
- Pengaturan, daftar profil, riwayat aktivitas, dan karantina: %LOCALAPPDATA%\ClaudeProfileManager
- Cadangan: folder pilihan Anda. Lokasi bawaan adalah “Claude Backups” pada kandar dengan ruang yang
  cukup.
- Berkas setiap profil tetap berada di lokasi penyimpanan Claude.


Pindah ke PC baru
-----------------
1. Di PC baru, instal Claude, buka sekali, lalu tutup.
2. Instal aplikasi ini.
3. Salin berkas cadangan (.cpm) ke PC baru.
4. Buka berkas dengan aplikasi ini. Pada tab Cadangan & transfer, pilih pemindahan ke PC lain,
   lalu ekstrak.
5. Masuk ke setiap profil dengan akun yang sebelumnya digunakan.
6. Pindahkan juga folder proyek Anda atau tentukan lokasinya saat mengekstrak cadangan.
Pemindahan sesi Cowork belum diuji.


Lisensi
-------
Profile Manager for Claude oleh Philip Droubi - https://github.com/Philip-Droubi
Hak cipta (C) 2026 Philip Droubi. Perangkat lunak bebas dan bersumber terbuka di bawah GNU General Public
License versi 3 saja, dengan ketentuan tambahan (bagian 7). Lihat LICENSE.txt dan NOTICE.txt. “Claude”
adalah merek dagang Anthropic. Anthropic tidak membuat, mengesahkan, atau memberikan dukungan untuk
aplikasi ini.

Panduan pengguna tersedia di bagian Kiat & tanya jawab. Di bagian Tentang, cadangan dan sesi yang telah
dihapus dapat dipulihkan selama 7 hari.
