# Kinoteka

**Kinoteka** je 64-bitni video i audio player za **Windows 10 i Windows 11**, izrađen u **C# / .NET 10 (LTS) / WPF (MVVM)** tehnologiji s **LibVLCSharp** reprodukcijom (ugrađeni kodeci) i prilagodljivim retro CRT sučeljem modeliranim u **Blenderu** po uzoru na legendarni televizor **Philips TX-12**.

U prozor načinu rada prikazuje se 3D kućište televizora s interaktivnim rotirajućim potenciometrima (kanal/playlista, brzina, veličina titla, glasnoća/utišavanje), dok pri prelasku u **cijeli zaslon (Fullscreen)** rubovi televizora i kontrolna ploča nestaju za čisti prikaz slike od ruba do ruba — a pri izlasku se automatski vraćaju.

---

## Značajke

- **Reprodukcija bez vanjskih kodeka (`LibVLCSharp` + `VideoLAN.LibVLC.Windows`)**
  - Video: `MP4`, `MKV`, `AVI`, `MOV`, `WMV`, `WEBM`, `FLV`
  - Audio: `MP3`, `WAV`, `FLAC`
  - Play/pauza, zaustavljanje, prethodni/sljedeći, skok `±10 s`, premotavanje s trenutnim i ukupnim vremenom
  - Glasnoća `0–100 %`, utišavanje, brzina `0.25x – 2.0x`
  - Hardversko dekodiranje s mogućnošću isključivanja u Postavkama
  - Automatski nastavak reprodukcije od mjesta zaustavljanja (sprema se u `%AppData%\Kinoteka\history.json`)
- **Titlovi i zvuk**
  - Ugrađeni i vanjski titlovi (`SRT`, `ASS`, `VTT`)
  - Automatsko učitavanje titla istog naziva iz iste mape
  - Ispravan prikaz hrvatskih dijakritičkih znakova `č, ć, ž, š, đ` (automatsko prepoznavanje i ručni odabir `UTF-8` i `Windows-1250`)
  - Podešavanje veličine (`50 % – 200 %`) i kašnjenja titla (`±100 ms`, `±500 ms`, poništavanje)
  - Odabir audio zapisa
- **Playlista i datoteke**
  - Otvaranje jedne datoteke, više datoteka ili cijele mape
  - Povlačenje datoteka/mapa (drag & drop) na prozor ili video
  - Bočna playlista: povlačenje za promjenu redoslijeda, pomicanje gore/dolje, brisanje, spremanje i učitavanje `M3U` / `M3U8`
  - Ponavljanje (isključeno / jedan / sve) i nasumični redoslijed (shuffle)
  - Popis nedavno otvorenih datoteka
  - Podrška za argumente naredbenog retka (*"Otvori pomoću"*)
- **Sučelje i kvaliteta**
  - Prilagodljiva rezolucija 3D Philips TX-12 sučelja (Blender Cycles renderi + `.blend` projekt u `tools/blender/`)
  - Svijetla (klasična srebrna) i tamna (antracit) tema
  - Hrvatski jezik u resursnoj datoteci (`src/Kinoteka/Resources/Strings.resx`)
  - Cijeli zaslon s automatskim skrivanjem kontrola i kursora nakon 3 s mirovanja
  - Način *Uvijek na vrhu*, *Mali prozor* i snimka kadra u `PNG`
  - Postavke u `%AppData%\Kinoteka\settings.json`

---

## Tipkovničke kratice

| Tipka | Radnja |
|---|---|
| `Space` | Play / Pauza |
| `Lijevo` / `Desno` | Premotavanje `-10 s` / `+10 s` |
| `Gore` / `Dolje` | Glasnoća `+5 %` / `-5 %` |
| `F` ili dvoklik na video | Cijeli zaslon |
| `Esc` | Izlaz iz cijelog zaslona / zatvaranje otvorenog panela |
| `M` | Utišaj / uključi zvuk |
| `N` / `P` | Sljedeća / prethodna stavka na playlisti |
| `L` | Prikaži / sakrij playlistu |
| `S` | Snimka trenutnog kadra u PNG |

---

## Pokretanje iz izvornog koda (Windows 10 / 11 x64)

Preduvjet: instaliran [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet restore Kinoteka.sln
dotnet run --project src/Kinoteka/Kinoteka.csproj
```

Otvaranje datoteke iz naredbenog retka (ili putem *"Otvori pomoću"*):

```powershell
Kinoteka.exe "C:\Putanja\Do\Filma.mkv"
```

---

## Izrada samostalne verzije (ne zahtijeva instaliran .NET)

Sljedeća naredba stvara potpuno samostalnu 64-bitnu verziju za Windows 10/11 u mapi `publish/Kinoteka-win-x64` zajedno s `.NET 10` izvršnim okruženjem i svim `LibVLC` kodecima:

```powershell
dotnet publish src/Kinoteka/Kinoteka.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish/Kinoteka-win-x64
```

Nakon toga pokrenite `publish\Kinoteka-win-x64\Kinoteka.exe` na bilo kojem 64-bitnom Windows 10/11 računalu.

---

## Blender 3D sučelje (ponovno generiranje)

3D model televizora (`tools/blender/KinotekaTV.blend`) i skripte za renderiranje svih PNG slojeva (`tools/blender/generate_decals.py` i `tools/blender/generate_tv_ui.py`) nalaze se u repozitoriju:

```bash
python3 tools/blender/generate_decals.py
blender --background --python tools/blender/generate_tv_ui.py
```
