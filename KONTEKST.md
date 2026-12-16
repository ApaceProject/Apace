# KONTEKST — całe repo po polsku

> Ten plik to jednorazowy przewodnik po całym projekcie: co jest gdzie, jak
> działa pipeline kosmetyków, jakie decyzje zapadły i dlaczego. Szczegóły
> techniczne żyją w `docs/*.md` — tu jest mapa i kontekst. Aktualizowany przy
> dużych zmianach (ostatnio: 2026-11-26 — **face-cosmetics recovery**
> (restore script, cache-proof landing, karta coverage), **fix-qr-permission-context**
> w patcherze, PR #4 iOS XAL keychain, „Cosmetics sources").

## 1. Co to jest

Apace to prywatny serwer + panel dla **Minecraft Earth** (zamrożony klient MCE
0.33.0, tytuł PlayFab `20ca2`) — gra oficjalnie martwa od 2021, ale klient nadal
się łączy i gra, jeśli podmienimy mu backend. Zestaw:

- **Apace.ApiServer** — emuluje wszystkie endpointy, których klient szuka
  (PlayFab `playfabapi.com`, Xbox Live `*xboxlive.com`, live.com, |
  environmentsettings itd.). Tu żyje cały pipeline kosmetyków.
- **Apace.LauncherUI (panel)** — Blazor Server: konfiguracja, zarządzanie
  graczami, plikami, kosmetykami; uruchamia serwer gry (Fabric 1.20.4) i
  ApiServer.
- **Apace-Launcher** (osobne repo) — aplikacja mobilna na Androida (PRoot,
  bez Gradle: `javac` + build-tools), która uruchamia cały stack na telefonie
  i aplikuje patche na APK/IPA klienta (patcher w tym samym repo).
- Serwer gry (Fabric) dostaje resource pack wygenerowany przez panel; klient
  MCE łączy się przez patched APK z adresem serwera (np. `e.choroszcz.org:1808`).

## 2. Repo — mapa

| Co | Gdzie |
| --- | --- |
| ApiServer (kontrolery, pipeline persona) | `src/Apace.ApiServer/` |
| Panel + zarządzanie | `src/Apace.LauncherUI/` |
| Baza (LiteDB/EarthDB) | `src/Apace.DB/` |
| Statyczne dane klienta (submodule `Earth-Restored/Solace.StaticData`) | `staticdata/` |
| Nasze nakładki na staticdata (skin pack twins, layout, StoreConfig) | `staticdata-extras/playfab/` |
| Manifest assetów (fakty: URL-e, sha256) | `staticdata-extras/playfab/mojang-assets.manifest.json` |
| Skrypty narzędziowe (crawl, build piece, probe) | `scripts/` |
| Dokumentacja głęboka | `docs/` |
| CHANGELOG (bardzo szczegółowy) | `CHANGELOG.md` |
| Publikacja (Docker, install) | `Dockerfile`, `install.sh`, `publish.ps1` |

Kluczowe pliki ApiServer (pipeline kosmetyków):

| Plik | Rola |
| --- | --- |
| `Services/LivePersonaCatalog.cs` | oferta, cache binarek, warm-up, lazy probe, kompatybilność geometrii |
| `Services/PersonaPackGate.cs` | wybrane pakiety (`packs.json`), bramka packów, knob-y |
| `Services/PersonaPieceTypes.cs` | grupy kategorii, bramka kompatybilności (`EvaluateCosmetic`) |
| `Services/PersonaRigRepairer.cs` | naprawa rigów w czasie serwowania (marker `r3`) |
| `Services/PersonaContentCrypto.cs` | AES kontenerów `ppack0.zip` |
| `Services/PersonaMissingPieces.cs` | registry „piece missing" (drop referencji z profili) |
| `Services/PersonaStubBinary.cs` | placeholder (importuje się, nie renderuje) |
| `Controllers/PlayfabApi/CatalogController.cs` | Catalog/Search + GetPublishedItem (oferta do klienta) |
| `Controllers/EarthApi/PersonaCdnController.cs` | pobieranie binarek przez klienta |
| `Controllers/EarthApi/MojangImagesCdnController.cs` | miniatury (lazy) |
| `Controllers/PlayfabApi/InventoryController.cs` | receipty z ContentKey (RS256) |
| Panel: `Services/LivePersonaCatalogSync.cs` | crawl marketplace'u → `index.json` |
| Panel: `Services/PersonaPackIndex.cs`, `MojangSkinPackBuilder.cs`, `MojangSkinTextureFetcher.cs` | pickery packów, build „Minecraft Default Skins" |

## 3. Dane na wolumenie (`<data>/mojang-assets/`)

- `persona-catalog/index.json` — skrawk marketplace'u (dedupe per piece UUID,
  ~12k pieces + skin packs). **Jedyny katalog** — nic z niego nie trafia do
  repo (fakty na wolumenie, kod w repo).
- `persona-catalog/items/<id>.json` — surowe metadane PlayFab.
- `persona-catalog/binaries/<itemId>.zip` — **mirror binarek** (warm-up).
- `persona-catalog/probe-state.json` — verdicty live/dead + URL-e.
- `persona-catalog/packs.json` — wybór packów i knob-y (hot-reload).
- `playfab/persona/*.zip` — mirror w tle (pliki ręczne/legacy nadpisują
  verdicty), `playfab/skinpacks/`, `images/`, `skins/`.
  **Knob „Enable legacy cosmetics”** (packs.json `enableLegacyCosmetics`,
  default ON): OFF = ten katalog jest ignorowany w całości (oferta, warm-up,
  dead→alive, serwowanie) — piece bez żywej binarki znikają z dressing roomu.

## 4. Pipeline kosmetyków (serce projektu)

```
Panel sync (co 24h / "Sync now")      ApiServer
  Catalog/Search (skip/top, ~1.4 r/s)   oferta = index ∩ binarki-na-dysku
  → index.json (~minuty)                (GetOffer / GetHiddenItemIds)
                  │
                  ▼
Warm-up (background, streaming)
  batch resolve: Catalog/GetItems, 20 id / paced call (bisect przy all-or-nothing)
  → od razu pobieranie (6 równoległych GET, CDN, bez pacera)
  → 404 na wszystkich kształtach CDN = dead verdict
  scope: skins ∪ selected bundles ∪ (wszystko gdy "Fill blank slots" ON)
                  │
                  ▼
Serwowanie: klient Widzi TYLKO piece z binarką na dysku
  (mirror-first: brak pliku = brak na liście — zero „wczytywanie…" w kółko)
```

**Fakty o CDN (zmierzone 25.11, 300-item sample):** ~48% katalogu żyje,
ale WYŁĄCZNIE na `content1/2.prod.catalog.playfab.com` (nowy CDN, nowe
republikacje). Wszystko hostowane na xforge (`xforgeassets001/002`) — martwe
na wszystkich kształtach (primary + alternatywy). Stary content z 2021
faktycznie został usunięty przez Microsoft; alternatywne kształty URL NIC
nie wskrzeszają (0/155). Miniatury żyją, bo mają własny lazowy tor
(live CDN URL → mirror GitHub `Daniel-Ric/Bedrock-Persona` → placeholder) —
dlatego „miniaturki są, a binarek nie ma": to dwie różne magistrale.

## 5. Wybrane pakiety i filler

- `packs.json` (`/Admin/PersonaPacks`): defaulty packów (theme tagi `tag.*`),
  granty per gracz, `categoryLimit`, `onlySupported`, `fillBlankSlotsWithRandomCosmetics`,
  `experimentalAutoRepairRigs`, `customSkeletonMode`, **`enableLegacyCosmetics`**
  (włącz/wyłącz mirror legacy — patrz sekcja 3).
  **Baseline (defaulty): limit 45, onlySupported ON, fill ON, auto-repair OFF,
  customSkeletonMode = FlatOnly, legacy cosmetics ON.**
- Akcesoria serwują się TYLKO z wybranych pakietów (theme tag ∩ allowed);
  skiny (`persona_skin` + MarketplaceDurableCatalog packs) zawsze.
- **Filler** („wypełnij puste sloty losowymi kosmetykami", default ON): pool =
  WSZYSTKIE zmirrorowane akcesoria przechodzące bramkę kompatybilności
  (deterministycznie, sort po item id), doklejany po pack-filtered przed
  limiterem grup — **każda kategoria wypełnia się kwalifikującymi się
  kosmetykami AŻ DO LIMITU (45)**. Warm-up ściaga binarki dla całego poola
  (scope = ten sam switch: ON → wszystko, OFF → selected bundles + skiny).
  Gdy OFF — pool pusty.
- **Limiter grup** (`ApplyGroupedCategoryLimit`): pierwsze 45 per grupa
  wygrywa — staticdata i customs liczą się pierwsze, potem pack-selected,
  potem filler. Grupy z layoutu; nieznane typy mają własny kubełek.
- **Cache oferty NIE może zamarzać**: ukryty zbiór (binarka na dysku?)
  odświeża się przez licznik `MarkBinaryLanded()` (każde lądowanie pliku).
  Poprzedni sygnał — mtime katalogu binarek — na Docker volume NIE DRGAŁ:
  oferta stała na 257 piece'ach mimo 759 pobranych, pool fillera na 255,
  a zakładki twarzy dostawały „matched no items". Objaw zamarznięcia w
  logu: „Blank-slot filler pool rebuilt: N candidates" z identycznym stampem
  przez wiele minut przy aktywnym warm-upie.

## 6. Kompatybilność i naprawa rigów (marker `r3`)

- Bramka (`EvaluateCosmetic`): hide przy positive evidence — format_version
  ≥ cap, particles, render controllers, brakujące texture binding, face bones
  (tylko face_accessory — ALE repair-aware: przy aktywnym serve-time
  transformie rewriter usuwa kość face, więc piece serwuje się zamiast być
  ukryta; bez transformy hide bez zmian), oversized head bounds.
- **customSkeletonMode = FlatOnly (default)**: piece z custom kośćmi NIE są
  ukrywane, bo strippem STAJĄ SIĘ płaskie — rewriter przy serwowaniu scala
  custom kości w najbliższy standardowy przodek (rigid, rest pose 1:1).
  Dzięki temu zakładki twarzy (head/eyes/mouth/face_accessory — prawie
  wszystkie mają custom kości) wypełniają się do limitu zamiast być puste.
  Ukryte pozostają tylko piece, których rewriter nie naprawi (particles,
  render controllers, texture binding, format cap, oversized bounds).
- **Face accessories wypełniają się jak reszta**: kość face rigu (MCPE-165232
  — klient jej nie binduje) nie blokuje już kategorii face_item: bramka
  przepuszcza face_accessory przy aktywnym transformie (FlatOnly itd.),
  a rewriter przy serwowaniu usuwa kość face (cubes → `head`/przodek;
  samotna kość face jest RENAMOWANA na `head` — reszta pose 1:1, bo
  origin/pivot cube'ów są absolutne). Bez transformy (skeleton mode `off`,
  auto-repair off) te piece pozostają ukryte jak dawniej.
- Head-family re-parent na `head` działa TYLKO gdy włączony auto-repair i NIE
  ma strip mode; subtree z rotacjami idzie ZAWSZE na rigid strip (rotacja
  wokół złego pivota to było „całkowicie psuje geometrię").
- **ANIMACJE: usuwane** — blok `animations` z geometrii, a pliki
  `*.animation.json` dostają pusty payload
  `{"format_version":"1.8.0","animations":{}}` (wpis w zipie zostaje,
  manifest się nie sypie). Piece ryzykowne TYLKO przez animacje serwują się
  statycznie.
- ETagi z markerem `r3`/`r3-strip`/`r3-flat` — zmiana markera = klient
  pobiera nową wersję.
- „Kolory ze złych części ciała" na niektórych piece'ach: podejrzewamy
  bindowanie tekstur po stronie klienta (piece referencuje teksturę, którą
  klient resolves do skóra gracza) — NIE wynika z rewriteru (ten nie dotyka
  UV/tekstur). Do diagnozy na próbce, gdy wróci temat.

## 7. Skiny klasyczne i statyczne

- Klient MCE nie ma skompilowanych piece'ów — wszystkie pobiera. Vanilla
  Standard pack (Steve/Alex) siedzi W KLIENCIE (`data/skin_packs`).
- „Minecraft Default Skins" buduje panel (`MojangSkinPackBuilder`) z 9 vanilla
  tekstur (minecraft.wiki, manifest kind `skin-texture`).
- `staticdata-extras/playfab/items/` = TYLKO to, czego live nie zastąpi
  (skin pack twins, layout `PersonaQueryManifest_V1.0`, `StoreConfig_V1.1`).
  **Bold Rabbit Feet** jest hardcoded w `CatalogController` (shop wymaga).
- **Usunięte 25.11:** 231 Microsoft persona pieces (dead linki + copyright)
  i Apace Cape (nie dało się wyekipować; kontener i receipty działały, klucz
  urządzeniowo niepotwierdzony).

## 8. Receipty / ContentKey

`InventoryController` serwuje JWS `Receipt` (RS256, własny cert z wolumenu)
z entitlementem `FriendlyId → ContentKey` dla **każdego** pack uuid, który
klient może pobrać (custom cosmetics + wszystkie piece z oferty + surowy index
+ staticdata). Klucz = wbudowany klucz Skin&Persona klienta. Bez wpisu klient
wisi na imporcie (download 200 → cisza). `GetReceiptIssuerCertificateAsPem`
serwuje twin certu.

## 9. Panel — strony

`/Admin/PersonaPacks` (marketplace management): karta **„Cosmetics sources”**
(„Enable legacy cosmetics” — packs.json, hot-reload; „Enable marketplace sync”
— config.json, bramkuje crawl + oba „Sync now”, default ON), karta
**„Cosmetics coverage”** (per zakładka dressing roomu: index / on disk / in
offer; czerwony badge = 0 w ofercie przy niezerowym indeksie — sygnatura
pustych face tabów; liczy wyłącznie na „Refresh”), `PackPicker`,
`Files` (przeglądarka wolumenu), `PlayerManagement`, `FabricLogs`,
`ImportBuildplate`, `LinkedAccounts`. Start serwera gry czeka na resource pack,
prompt o map key, autodetekcja LAN IP. Konfiguracja systemowa: live marketplace ON/OFF,
interval syncu, consent na Mojang assets.

## 10. Apace-Launcher (mobilne) — skrót

Osobne repo `ApaceProject/Apace-Launcher` (push → `main` = CI buduje APK).
Kanał „dev" porównuje wersję z obrazem `ghcr.io/apaceproject/apace:dev`,
„main" z GitHub Releases. **Prompt update (od v1.1.15):** nowsza wersja +
webserver OFF (STOPPED/ERROR) + brak aktywnego snooze → dialog **przy każdym
otwarciu apki** (bez gate'u „raz na wersję"); przy działającym serwerze bez
dialogu. Auto-start czeka na decyzję („Update” → svcUpdate, „Later” → start).
APK aplikuje się z panelu (podpisane download URL-e).

Patcher APK/IPA w tym repo (`src/Apace.LauncherUI/Patcher/` + łatek w
`repos/Minecraft_Earth_Patcher/src/Core/Patches/*.patch`): łatka
**fix-qr-permission-context** (Android, **default ON**) naprawia crash
skanera QR multiplayer — NPE na statycznym `MainActivity.mInstance` w
`genoa.Permission` (fallback na `ActivityThread.currentApplication()`) +
guardy `DeviceOrientation`/`AndroidNFC` (konstruktory budowane przez genoa
JNI bez ExceptionCheck; NFC degraduje do „unavailable"); zweryfikowana na
urządzeniu (Android 16, 26.11). Łatka **fix-arcore-session-race**
(default ON) — hex-patch 4 bajtów w libgenoa.so @ 0x10158E8:
`AndroidAR::stop()` niszczy sesję AR SYNCHRONICZNIE (był jedyny asynchroniczny
call-site → wyścig `ArSession_create` z trwającym `ArSession_destroy`
w ARCore 1.50 Dynamite → SIGSEGV/Breakpad przy ponownym wejściu na ekrany AR
skanera). Standalone patcher z P1–P7: `~/mce-qr-patcher/patch_mce_qr.py`
(poza repo), APK terenowe QRfix3.

## 11. CI/CD

- Apace: push → `dev` = Lint + **Docker image `:dev`** (na którym działa
  telefon kanałem dev); tagi/wersje = release.
- Apace-Launcher: push → `main` = artifact `ApaceLauncher` (APK).
- Stan (26.11, po face-recovery pushu): `dev` @ `6e92d63` — restore script,
  cache-proof landing binarek, karta coverage, łatki QR w patcherze
  (permission-context + arcore-session-race), fix multiplayer
  encounters/state, cisze w logach marketplace.

## 12. Skrypty (scripts/)

`fetch_persona_catalog.py` (legacy crawl), `probe_persona_tags.py` (tagi packów),
`generate_mojang_asset_manifest.py` (manifest), `build_apace_piece.py`
(kontenery ppack0), `extract-persona-pieces.py` (piece'y z resource packa
klienta), `validate_theme_packs.py`, `smoke_live_catalog_sync.py`,
**`restore_persona_mirror.py`** (ratunek 234 binarek persona z historii git
`8e0ec99^` → wolumen; `--list/--target/--tarball/--verify`; odmowa zapisu w
worktree), `update.sh/ps1`, `tailscale-setup.sh`, `entrypoint.sh` (Docker).

## 13. Decyzje i pułapki (chronologicznie, najważniejsze)

1. Klient jest zamrożony na geometrii ≤1.16.0 i standardowym rigu — wszystko
   poza tym = ryzyko (bramka), chyba że rewriter naprawi.
2. **Mirror-first** — klient nie może zobaczyć piece'a bez binarki na dysku
   (wcześniej: „wczytywanie…" i nic). Zasada nadrzędna.
3. Metadane = fakty (repo nic nie zawiera); binarki = wolumen; **zero
   Microsoft-copyright w repo** (231 piece'ów i miniatur już nie ma).
4. Receipt musi obejmować KAŻDY uuid, który klient może zażądać (inaczej
   wiszący import).
5. PlayFab API: Search bez Contents; GetItems all-or-nothing (bisect!);
   ContinuationToken nie działa (skip/top).
6. Patcher przyjmuje TYLKO oryginalny APK/IPA (hash check, hard fail).
7. Domyślne limity: ≤2 req/s do PlayFab API; CDN GET-y bez pacera (max 6
   równolegle w warm-upie).
8. **PR z zewnątrz**: tylko dev, squash-merge z konwencjonalnym tytułem;
   PR-y dotyczące Adventures/seasons/Challenges czekają (release-check).
   Release/tagów NIE robimy samodzielnie — tylko użytkownik.
9. **Face-cosmetics recovery (26.11)**: jedyny źródło binarek twarzy (era
   2019, CDN martwe globalnie) = 234 zipy z historii git (`8e0ec99^`); do
   repo NIGDY nie wracają (copyright), lądują na wolumen przez
   `scripts/restore_persona_mirror.py`. Cache oferty musi widzieć lądowanie
   z KAŻDEGO procesu (content stamps + wymuszony rebuild co 60 s — dir-mtime
   i licznik `MarkBinaryLanded` nie obejmują ręcznych/panelowych zapisów).
   Binary-less listowanie twarzy pozostaje ZAKAZANE (equip wisi — b4dbde5).
   Knob `deadRetryHours` (packs.json, default 24, hand-edit only).
10. **`server_jars/*.jar` NIGDY nie przebudowywać z forków (27.11 — wypadek)**.
    Jar fountain w repo to prebuilt z Apace-Rework (`a121f31`); jego źródła
    nie istnieją w żadnym repo na tej maszynie — fork
    `ApaceProject/Fountain-bridge` nie ma ani jednego commita z
    `RemotePlayers` (klasy renderujące zdalnych graczy jako nametagi i
    przechwytujące `AddPlayerPacket`, na którym klient Genoa pada).
    Przebudowa z forka = ciche usunięcie multiplayera (kick, gdy w
    instancji jest drugi gracz). Tak właśnie zepsułem dev w `65aa00f`
    (opisane błędnie jako „tylko logi"); cofnięte w `62a009d`.
    **Jedyne ważne binarki: te z Apace-Rework / z `main`.** Instrumentacja
    mostku i PR #1 z forka NIE są shipped. Przed zmianą czegokolwiek w
    `server_jars/`: porównać listę klas z wersją z `main`.
    **Wyjątek: kanał content (15.12).** Obraz `apace:content` dostaje
    jara `fountain-0.0.2` automatycznie (Dockerfile `BRIDGE_JAR_URL`),
    ALE to nie jest build z forka: CI forka buduje STOCK jar z `main`
    (RemotePlayer!) i nakłada na niego tylko `EntityTranslator` (case'y
    sniffer/camel, skompilowane pod classpathem stock jara — `overlay/`
    w forku + merge w `build-jar.yml`). Raw build z forka NIGDY nie
    wychodzi poza CI. Runtime rozwiązuje jara po wzorcu wersji
    (`TryFindCompatibleFile`, najwyższa ≥ 0.0.1) — 0.0.2 wygrywa z 0.0.1
    bez zmian w panelu; testy: `ServerJarResolutionTests`.

## 14. Znane problemy / otwarte wątki

- **Crash #2 — drugi guzik skanera QR (ekrany AR)**: root-caused w
  disassembly (asynchroniczny destroy w `AndroidAR::stop()` → wyścig z
  `ArSession_create`; SIGSEGV łapany przez Breakpad — crash-buffer pusty,
  minidumpy na urządzeniu `/data/user/0/com.kotpasztet.apace/files/error/minidump/new/*.dmp`,
  pull wymaga roota). Fix = łatka `fix-arcore-session-race` (default ON) +
  QRfix3 w terenie; **potwierdzenie w terenie oczekiwane** — jak crash wróci,
  wyciągnąć .dmp (root) i wrócić do hipotezy P4 (mutex w `_tryInitialize`).
- **Multiplayer „Couldn't connect" po skanie QR** — naprawione (26.11):
  `encounters/state` odpowiadał 400 na każdy poprawny request (JsonElement
  boxing); teraz 200 + Pristine. Reszta flow (join/instances, partitions)
  działała. Po HTTP gość łączy się przez bridge Bedrock (UDP 19132) — jak
  „timed out" wróci mimo fixa, podejrzeniem jest routing bridge/launchera,
  nie EarthApi.
  Root cause „timed out" u gości z internetu (26.11): klient wybiera
  `ipV4Address` z odpowiedzi instancji, a mobile launcher ma default
  `settings.IPv4 = 127.0.0.1` (Settings.cs) — adres nieosiągalny z sieci, do
  tego UDP 19132 musi być osiągalny od gościa. Fix = konfiguracja: Server
  Options → IPv4 na adres publicznie osiągalny dla gości + restart „Buildplate
  Launcher" (publicAddress czytany tylko przy starcie) + forward UDP 19132 /
  Tailscale; TCP 19132 refused z zewnątrz jest NORMALNE — bridge jest UDP-only
  (RakNet). Fix `encounters/state` (26.11) wymaga obrazu `:dev` na telefonie.
  **Kick „od razu” na dev (27.11)** — spowodowany przeze mnie: jar fountain
  bez `RemotePlayers` (patrz §13.10). Jary przywrócone z `main` w `62a009d`;
  **po wdrożeniu dev z tym commitem multiplayer ma wrócić do stanu z main —
  wymaga potwierdzenia w terenie (2×iPhone, iPhone+Android)**. Odrębne,
  nadal otwarte: gość wisi ~30 s na `buildplate_loading_screen` po udanym
  `playerConnected` (log z 19:25 i z 22:03). ApiServer tego nie widzi —
  potrzebny **log launchera buildplate** (`Instance.cs`: „Creating
  instance … on persistent Fabric server", „Instance … is ready", „host
  player must connect first") i **log Java Server** (zakładka w panelu).
  Od `2e9cf49` powód wcześniejszego stopu instancji trafia do loga
  ApiServer jako Warning i do body 500.
- **Face cosmetics (eyes/mouth/face_accessory/hair) — mechanizm domknięty,
  czeka na potwierdzenie w terenie** (26.11). Diagnoza: jedyny warunek
  zerujący te zakładki to brak binarki na dysku (pack/compat gate ich w
  ogóle nie dotyka); binarki 2019 martwe na CDN. Wgrane: restore script
  (§12/§13.9), cache-proof landing (§13.9), histogramy oferty + karta
  „Cosmetics coverage” (§9). **Do zrobienia na instalacji**: wypchnąć obraz
  `:dev` z tym HEAD, lądować mirror (`--target` na hoście docker albo
  `--tarball` + adb push + untar do `<data>/mojang-assets/playfab/persona/`),
  restart ApiServer, sprawdzić kartę coverage i equip w grze. Pokrycie po
  restore: hair 41/139, eyes 31/57, mouth 18/35, skin 7/37,
  **facial_hair 0/39** (tab pusty bez nowego materiału — craft to jedyna
  droga), face_accessory do pomiaru po restore. „Podstawowe” pozycje twarzy
  (plain_eyes/plain_mouth/body) są wbudowane w klienta — nie od nas.
- **Skin packs (Classic Skins row) masowo dead na CDN** — pack zipy z 2021
  404; vanilla Standard w kliencie działa, reszta czeka na cud.
- Text binding „złe kolory” na części piece’ów — do diagnozy (sekcja 6).
- Emotes: w indexie (~2.2k), ale layout klienta nie ma zakładki — nie oferowane.
- Kanał dev: obraz musi zawierać HEAD commitu; launcher pilnuje
  `ciPending` i re-checkuje co 3 min.

## 12. Content update 1.20.4 (branch `feat/mce-1.20.4`, licencja zamknięta)

Wyzwanie: „dosłownie zaktualizować MCE do 1.20.4" — custom API mobów/bloków/itemów,
każdą drogą (resourcepack, patcher, serwer, bridge). Cały nowy kod pod
`LICENSE-CONTENT-UPDATE.md` (anty-kopiowanie/anty-reimplementacja/anty-AI), nie MIT.

| Element | Gdzie |
| --- | --- |
| Definicja contentu (`content-update.json` na data-volume; fallback sniffer+camel w kodzie) | `src/Apace.ContentUpdate/ContentDefinition.cs` |
| Injektor (tappable z klona krowy + realne modele z bedrock-samples v1.20.40.1; itemy: ikona + item_texture/items_client + katalog `items_content.json` z UUID v5) | `src/Apace.ContentUpdate/ContentInjector.cs`, `TappableWriter.cs` |
| Pseudo-mózg animacji (rewrite kontrolerów na query.life_time + math.random; niuchanie/dig bez flag serwerowych) | `src/Apace.ContentUpdate/AnimationControllerRewriter.cs` |
| Bridge: patch rejestrów w jarze (entities rid=max+1, blocks_java substytucje) | `src/Apace.ContentUpdate/BridgeRegistryPatcher.cs` |
| Panel: strona „Content update" + REST `api/content` | `Components/Admin/Pages/Content.razor`, `Controllers/ContentController.cs` |
| Fasada panelu (served pack = staticdata/resourcepacks/vanilla.zip) | `Services/ClientContentPackBuilder.cs` |

Kluczowe fakty: klient spawnuje tappable PO nazwie ikony z API (= identyfikator encji z
packa); bridge czyta rejestry TYLKO z jarа (klaspath); EntityTranslator to hardcoded
switch — case'y sniffer/camel wypchnięte do forka Fountain-bridge (fefed52), **jar
wymaga rebuildu u operatora** (customowe zależności: connector-plugin-base +
bedrock-connection Genoa). Testy: 1042 zielone, 25 czerwonych = baza sprzed zmian.
Fix patchera (pełny pack zamiast mob-only — crash FiveCrystalSlots): dev `caf3adc`.

### 12.1 Fale 1–NE (wdrożone 15–16.12, commits 7473691→b8c26b1)

Fala 1–2: moby (sniffer, camel, goat, allay, tadpole, hoglin, zoglin, piglin,
piglin_brute, frog, axolotl, strider) — tappable z własnych assetów moba; fala 2.5:
terrain-aware spawny (Terrain.cs czyta wyrenderowany kafel mapy — grayscale AreaType
z renderTile po event-busie; woda/ląd/jezdnie/piasek; brak danych = wolne miejsce);
fala 3: ~50 itemów 1.20 + brush (TOOL, MaxWear=3, craft feather+stick+gold) +
suspicious sand (klon sand_mound, 4 etapy teksturowe, bramka szczotki w TappablesController);
fala 3.5: mob-itemy z jajkami spawnu (kolekcja, katalog MOB) + złote tappable
(tint tekstury ikony, vinieta EPIC, ~1–2‰) + łańcuchy wyzwań (ChallengeChains.cs,
dzienne ×3 / tygodniowe ×5); fala NE: kryształ netherowy (`adventure_crystal_nether`,
LEGENDARY) → `adventures/nether` konsumuje item, okno 15 min na event-busie →
generator otwiera bramkę lawy (pula: pigliny/hoglin/zoglin/strider + gold_block
+ purple chest tappable).

### 12.2 Self-heal serwowanego packa (16.12 — root cause „allay NADAL stoi")

Root cause: `ServedPackHasContent` sprawdzał TYLKO id-ki tappable w metadanych —
fix hovera (d17012a) nie zmieniał żadnego id, więc po aktualizacji obrazu iniekcja
była POMIJANA i mapIdle allaya w served packu nigdy się nie przebudował. Naprawa
(3 warstwy): **stamp** (`tappables/apace_stamp.json`: wersja pipeline'u +
SHA-256 definicji; `ContentInjector.PipelineVersion` bump przy zmianie logiki
wyjścia — każda zmiana wymusza reinjekcję przy starcie generatora) + gruntowny
check (block tappables + złote warianty w metadanych) + **merge-heal definicji**
(`content-update.json` zamarznięty na starszej fali dostaje domyślne wpisy po
id i brakujące pola na istniejących — pole w pliku zawsze wygrywa; panel flaguje
heal). Dodatkowo: **mutacje packa seryjnie przez jeden mutex międzyprocesowy**
(`ServedPackSurgery.Gated`) — panel (iniekcje, push) i generator (swap palety).

### 12.3 Palety mapy GPS + event netherowy wizualnie (16.12)

Kolory mapy GPS siedzą w `map/biome_palette.json` **w resource packu** —
`"MapBiome"` w definicji: `winter` (grudzień default; śnieg, lód, białe plaże),
`nether` (event), `plains` (oryginał, backup `biome_palette.plains.json`,
restore bajt w bajt). Generator (właściciel okna) przy evencie: swap palety na
nether + bump manifestu (klienci re-download), revert po oknie; okno w
`nether-window.json` (end + steady) — restart w trakcie re-armuje revert,
po cichu zakończone = restore przy starcie. Panel przy starcie komponentu leczy
paletę do definicji (chyba że okno aktywne). Fallback: 24h cache kafli nie jest
problemem (kafle = grayscale area types; kolor robi PALETA z packa).

### 12.4 Reszta NE: sklep rotacyjny + kategoria nether (16.12)

Sklep rotacyjny: `Services/DailyRotationShop` (ApiServer) — 6 ofert premium/dzień
w rubinach, deterministycznie per data UTC (seed = DayNumber, Fisher-Yates),
InventoryItemOffer (kształt workshop-boostów) + rebuild Home L1 manifestu (append
id ofert do query z InventoryItemOffer — tab boosts); zakup przez fallback w
`ProcessPurchase` → ten sam grant co boost. Item id = UUID v5 z contentu
(pinned w kodzie). Kategoria „Adventures — Nether": folder `nether` w
DefaultFolders + `NETHER` w RarityE + syntetyczny crystal type (PickWeight 0);
pula pusta (treść = backlog po testach).

### 12.5 Nocne fale B (16.12, commits 6d87635→d97fa04)

**B-1 (6d87635):** spawn point próbkowany PRZED wyborem obiektu — kafel wybiera pulę
kandydatów indeksowaną per area type (prefetch w ctorze); wagi biome × sezon mnożą się
przy losowaniu (sniffer=las ×8/wiosna ×8, camel=piasek/lato, goat=góry/zima — zimą mapa
i tak śniegowa); pula lawowa kandyduje WYŁĄCZNIE w oknie NE (z terenem ON i OFF).
Łańcuchy wyzwań: reference id = UUID loc (karty pokazywały zero GUID i surowy klucz),
locy pl_PL/en w master_loc_contents.json. Jajko moba = drop-sygnatura (~1/8, było ~1/70).

**Allay fix właściwy (1b490ba):** pozycje w animacjach bedrockowych są w PIKSELACH
(1/16 bloku — humanoid base_pose = 24, krowa mapIdle = −16.9). Hover z d17012a wpisywał
wysokość 2 bloków jako 2 piksele = 0.147 bloku — allay „lewitował" milimetry. Teraz:
×16 przy wejściu (root na 32 px, buja ±5.6 px, pełny sinus), lotnia z mappingu „fly"
entity definition, a bez niego idle-fallback. Golden dziedziczy tę samą animację.

**Sezony pod kalendarz (7ca2a2e):** `MapBiome: "seasonal"` (NOWY DEFAULT) —
`ContentInjector.ResolveMapTheme` rozstrzyga do konkretnego motywu PRZY KAŻDEJ decyzji
(injection, stamp, self-heal generatora): XII–II winter, IX–XI autumn (NOWA paleta:
bursztyn, rdzawe lasy, szaro-turkusowa woda, ochra), III–VIII plains (zielenia packa).
Pack i stamp zawsze niosą KONKRETNY temat (nigdy alias); nether-override nadal wygrywa
w oknie; config usera z konkretnym motywem wygrywa z kalendarzem.

**END (d97fa04):** enderman/endermite/shulker (THE_END, HOSTILE, ląd) + ender_crystal
(samples `ender_crystal` — Fly=1, lewituje i kręci się na własnej animacji „move";
render controller = tylko Texture.default, controllers=null jak strider). Łupy: pearl/
eye/chorus/popped (ikona `chorus_fruit_popped` — bedrockowa nazwa!)/shell +
adventure_crystal_end (ikona = hue-shift kryształu nether na cyjan, staticdata-extras).
Złoty jackpot: perły/oczy wagi złota, muszle wagi netherite. BiomeE.THE_END +
CatalogController „TheEnd" (wzór NETHER→„Hell"). Registry items_catalog.json +10 uuid
(skrypt scripts/registry_items_end.py; UUID wg ContentInjector.ItemUuid v5 — NIE
wymyślać ręcznie!). Pinned ExpectedDefaultDefinitionJson zregenerowany (16 mobów).

**„Stifft" = The Sift:** 4. wymiar z Minecraft LIVE IX 2026 (premiera 2027; mob „blub" —
mały króliczo-podobny; teren łososiowy, blade drzewa). Assetów brak w bedrock-samples
(nawet entity def) → teraz tylko decyzja: motyw mapy „sift" dołożymy, gdy assets
wylądują; blub czeka na samples.

### 12.6 Kontrakt klienta 0.33 — lekcje z raportu z gry (16.12, fiks po falach)

Trzy bugi z terenu, trzy twarde reguły klienta genoa 0.33:
1. **Zamknięty enum biomów journala** — katalog itemów mapuje journalEntry.biome na
   string, ale klient parsuje go do SWOJEGO enuma (2019: brak THE_END; „Hell” zamiast
   „Nether”, „Swampland”, „SunFlowerPlains”). JEDEN nieznany string = klient odrzuca
   CAŁĄ odpowiedź /inventory/catalogv3 → journal się nie ładuje, tap nie daje łupu
   (itemy nie dochodzą do klienta). Fix: THE_END → „None” na wire (wewnętrzny enum
   zostaje). Zasada: nowe „enumy” klienta = NIGDY na wire; tylko wartości z vanilla
   items.json.
2. **Nazwy wyzwań tylko z baked templates** — klient rozwiązuje nazwy/ikony wyzwań
   WYŁĄCZNIE z wypalonych w kliencie 14 szablonów (zestaw vanilla daily). master_loc_
   contents.json NIE jest konsultowany dla kart wyzwań (28 kluczy challenge_ w locu to
   strona serwerowa). Własny UUID = gibberish („challenge_jdjirkvnlalvjd”). Fix: kroki
   łańcuchów jeżdżą na vanilla referenceId (14 znanych, rozdzielone), klucze i grupy
   jako GUID-y (klient parsuje KAŻDY id jako GUID; „daily-chain”/„chain-daily-1”
   łamały parse).
3. **Redeem nie może ginąć na braku itemu w katalogu** — GetItem(id)!.Experience → NRE
   → 500 → w grze „animacja ułamek sekundy, zero łupu”. Fix: null-safe (item bez XP,
   log warning). Plus root cause: **katalog ApiServer bywał wesoły raz na proces** —
   panel pisze items_content.json, ApiServer trzyma pre-Apply wersję w pamięci →
   StaticData.Catalog teraz re-stempuje mtimes plików merge i przebudowuje się.
4. **Kryształy = ADVENTURE_SCROLL** — klient używa kryształów WYŁĄCZNIE przez zakładkę
   Adventures → POST adventures/scrolls/{itemId} (endpoint odrzuca typ ≠ ADVENTURE_SCROLL).
   Nasz kryształ netherowy był zwykłym ITEM-em → martwy przedmiot, event nieosiągalny
   („jak aktywować nether event?”). Fix: kryształ = ADVENTURE_SCROLL, nazwa goła
   `adventure_crystal_nether` (BEZ prefiksu minecraft:), useType CONSUME; endpoint
   scrolls przy zużyciu KRYSZTAŁU NETHEROWEGO otwiera okno (publish na busie — to samo,
   co słucha generator) + spawnuje zwykłą przygodę (klient oczekuje przygody w
   odpowiedzi). Login day 3 = kryształ netherowy (zamiast uncommon; common i tak leci
   codziennie). Zasada: przedmioty „do użycia” jeżdżą na typach vanilla (ADVENTURE_SCROLL
   + CONSUME), nie na własnych endpointach klient nie zna.

**Testy:** 1116 total / 1098 zielonych / 18 znanych środowiskowych (te same co na
czystym HEAD; +3 nowe: flush foliage, paleta verdant, kształt kryształu nether).

### 12.7 Verdant + foliage flush (odbudowa commita z recycle, 16.12)

Mapa GPS à la Pokemon Go: slot III–VIII kalendarza seasonal → paleta **verdant**
(lasy świerk, parki jasno, boiska pitch, pola oliwkowe, woda niebieska, drogi asfalt,
ścieżki ziemia, budynki szarość; niepomalowane area → 80% wash w trawę). Jawne
„verdant” w MapBiome (+ walidacja — komunikat obiecywał, zestaw nie znał!). Explicit
plains = oryginał bajt w bajt. **Foliage flush:** drzewa 3× na lasach/parkach
wiosną i latem (mnoży się z wagami biome/season wpisów). PipelineVersion → 4.

**Testy nocne:** 1111 total, 1086 zielonych, 25 failów = znane środowiskowe (pusty
submodule staticdata w sandboxie; potwierdzone identyczne na czystym HEAD stashem).

### 12.8 Poranek 16.12 po raporcie z gry — siedem fal na feat/mce-1.20.4 (nadal ten dzień)

Raport: „striders po overworldzie, camels/goats wszędzie, zamiast moba wypada piasek,
wielbłąd ma wypadać dosłownie wielbłąd jak w MCE, nadal dziennik nie działa, jeden
challenge ma bullshit nazwę” + ERR z logu serwera: „Background pack re-injection
failed: Malformed geometry for 'enderman'”. Root cause kaskadowy, każda fala osobny
commit (KotPasztet):

1. **Legacy geometry 1.8** — enderman/endermite/shulker w realnych samples v1.20.40.1
   jadą w starym formacie (klucz `geometry.enderman.v1.8` na szczycie pliku), parser
   znał tylko 1.12 `minecraft:geometry` → KAŻDA iniekcja od fali END ginęła → pack bez
   end mobów, palety (stąd brak śniegu na mapie!), itemów, jajek, stampki. Testy były
   zielone bo fixture'y pisały geometrię w 1.12 (klamały!). ParseGeometry normalizuje
   legacy→1.12 przy parsowaniu; fixture'y end trio = legacy. Zasada: **fixture musi
   odwzorowywać realny format samples, nie idealny**.
2. **TGA w inject path** — e2e na prawdziwym packu genoa wykopało NASTĘPNY blok:
   AddMob robił `File.Copy` tekstury → bajty TGA lądowały w `.png` celownikach, gilding
   złota padał na dekodowaniu. Wszystkie copie tekstur przez TextureAsPngBytes.
3. **Strider terrain** — WithCollection nadpisywało `Terrain=lava` stridera domyślnym
   `land` → stridery po overworldzie. Teraz terrain mobka wygrywa gdy call nie pinuje.
4. **Biome GATE zamiast bias** — mapy biomów tylko przeważały 8×; twarde bramki jak
   w MCE: camel TYLKO piasek, koza TYLKO skała, sniffer TYLKO las. Poza biomem = brak
   kandydatury, kafel bez gruntu nie spawni mobka w cyklu.
5. **Jajko w KAŻDYM secie** — „tap the camel, GET the camel”: wielbłąd przychodzi z
   każdym tapnięciem (stack 1-1), lup tematyczny to bonus.
6. **Gołe nazwy w katalogu** — items.json vanilla: ZERO prefiksów `minecraft:` na 688
   nazwach; klient rozwiązuje item po gołej nazwie (klucze item_texture.json gołe).
   Rekordy z prefiksem = nierozwiązywalne → journal nie ładuje się w ogóle. Wszystkie
   rekordy contentu (itemy + 16 mobów) jadą gołymi nazwami.
7. **Login parent na templacie vanilla** — tytuł karty challenge'a klient rozwiązuje
   WYŁĄCZNIE z 14 wypalonych szablonów; parent logowania jechał własnym GUID-em =
   jedyna karta z gibberish nazwą. Teraz jedzie wolnym szablonem 2619913d.

**E2E harness** (scripts/, poza repo): pełny `ContentInjector.Inject` default definition
na PRAWDZIWYM community genoa pack + realnych samples v1.20.40.1 — iniekcja przechodzi
end-to-end, stampka z `"map": "winter"` (grudzień!), wszystkie ikony, klony cow dla end
trio. **10× gate: STABLE 1117/1099/18 znanych** (fix w skrypcie: porównanie failing-set
bez duracji xUnit — `[< 1 ms]` vs `[1 ms]` robiło fałszywy UNSTABLE).

**Testy:** 1117 total / 1099 zielonych / 18 znanych środowiskowych.
