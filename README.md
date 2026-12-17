# ULTRALAN

**ULTRAKILL** için ara sunucusuz, doğrudan **P2P LAN** çok oyunculu modu.

- **İndirme Sitesi:** https://omrcooking.github.io/ULTRALAN/
- **Releases:** https://github.com/omrcooking/ULTRALAN/releases/latest
- **Önerilen P2P Tünel (İnternetten Port Açmadan Oynamak İçin):** [Mochi](https://omrcooking.github.io/mochi/)

## Özellikler
- Ana menüye **PLAY LAN** butonu ekler (oyun içinde `F9` ile de açılır).
- Tamamen **saf UDP P2P** mimarisi (ara sunucu gerektirmez).
- **Mochi**, **Hamachi**, **Radmin VPN**, **ZeroTier** ve yerel **LAN** ile uyumludur.
- Bölüm senkronizasyonu, Co-op düşman hasarı/ölümü, isteğe bağlı PvP (Friendly Fire), silah izleri, `T` sohbet ve `TAB` oyuncu listesi.

## Kurulum
1. [Releases](https://github.com/omrcooking/ULTRALAN/releases/latest) sayfasından **`ULTRALAN_Installer.exe`** dosyasını indirip çalıştırın.
2. **INSTALL / UPDATE ULTRALAN** tuşuna basın (BepInEx 5 + `ULTRALAN.dll` otomatik kurulur).
3. İnternet üzerinden arkadaşlarınızla port açmadan oynamak için [Mochi](https://omrcooking.github.io/mochi/) kullanabilirsiniz (`127.0.0.1` + `24642` / `7777`).

## Kaynak Koddan Derleme
```powershell
dotnet build ULTRALAN.csproj -c Release
dotnet publish Installer/ULTRALAN_Installer.csproj -c Release -o dist
```
