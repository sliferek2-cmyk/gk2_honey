# GK2 Honey 0.1.1 alpha

**Ogrodnik z winnicy może zbierać miód i wosk pszczeli w przerwach między pracami przy winogronach i chmielu.** Mod działa samodzielnie w grze jednoosobowej. Nie wymaga wyznaczenia inżyniera w F9 ani zatrudnienia kolejnego zombiaka.

## Instalacja przez Live Sync

1. Zrób kopię zapisu. Zamknij grę i GOG Galaxy.
2. W [GK2 Mod Managerze](https://github.com/sliferek2-cmyk/gk2_GK2-Mod-Manager) wybierz **Live Sync • GitHub**.
3. Zaznacz **GK2 Honey (alpha)** i kliknij **Zainstaluj wybrany mod**.
4. Wczytaj grę jednoosobową. Przypisz do winnicy ogrodnika z łopatą i zostaw miejsce we wspólnych skrzyniach tej strefy. Zbiór jest domyślnie włączony.

Wymagany jest Windows z BepInEx 5 i HarmonyX oraz Graveyard Keeper 2 w wersji 1.013.6.4038afd58a z **QuickSave v2 + Water Fix (GK2 Fixes)**. Instalator i mod sprawdzają SHA-256 pliku gry. Obsługiwany skrót to `7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4`.

Możesz też wypakować [ZIP](https://github.com/sliferek2-cmyk/gk2_honey/archive/refs/heads/main.zip) i uruchomić `Zbuduj-i-zainstaluj.cmd`. Instalator kompiluje mod lokalnie, korzystając z kompilatora .NET Framework lub SDK .NET. Zapisuje plugin w `BepInEx\plugins\GK2.Honey\GK2.Honey.dll`. Pliki gry pozostają bez zmian.

## Kiedy ogrodnik pójdzie do ula

- Gra najpierw sprawdza własne zlecenia. Jeśli ogrodnik jest na stanowisku z pustym bagażem i gra nie przydzieli mu pracy, mod sprawdza zapotrzebowanie i ule najwyżej raz na 9 minut aktywnej rozgrywki (domyślnie). Pierwsza próba po wczytaniu jest natychmiastowa, a pauza nie odlicza czasu. Już rozpoczęty zbiór może zakończyć się po pojawieniu się kolejnego zlecenia.
- Zasięg obejmuje strefę `vineyard`. Mod rozpoznaje odnawialne obiekty po definicji zbioru i produktach `honey` oraz `beeswax`. Pomija dzikie ule oznaczone jako dzikie lub leśne, obiekty przenoszone, zajęte i objęte innym zleceniem. Obowiązują wymagania gry dotyczące umiejętności i narzędzi.
- Gra prowadzi ogrodnika do celu i wylicza plon. Ogrodnik przenosi go w bagażu, a przy rozładunku umieszcza we wspólnych skrzyniach winnicy. O wyborze konkretnej skrzyni decyduje gra. Jeśli po zbiorze zabraknie miejsca, zwolnij miejsce na rozładunek.
- Mod zleca jeden zbiór naraz. Sprawdza miejsce na przewidywany plon przy wysyłaniu ogrodnika, na miejscu i przed użyciem narzędzia. Z aktywnym Global Stock Managerem 0.1.5 uwzględnia limity F6. Gdy zabraknie miejsca choćby na wosk, cały ul czeka. Prognoza uwzględnia maksima z definicji losowych plonów i może być wyższa od faktycznego zbioru.
- Przy braku trasy lub po 120 sekundach mod zwalnia własne zlecenie. Przed zapisem odwołuje niezakończony kurs do ula. Gra nadal zarządza zebranymi przedmiotami. Po powrocie na stanowisko ogrodnik może ponowić próbę.

## Ustawienia i diagnostyka

Po pierwszym uruchomieniu zamknij grę i w razie potrzeby edytuj `BepInEx\config\pl.gk2.honey.cfg`.

```ini
[Honey]
Enabled = true
Diagnostics = false
ScanMinutes = 9
StartPercent = 50
HoneyTarget = 100
WaxTarget = 100
```

`Enabled = false` wyłącza nowe zlecenia. `Diagnostics = true` zapisuje rozpoznane typy uli, zlecenia i powody oczekiwania w `BepInEx\LogOutput.log`. Jeśli gotowy ul pozostaje nietknięty, sprawdź łopatę i umiejętności ogrodnika, magazyn w winnicy oraz limity miodu i wosku w F6. W logu wyszukaj `GK2 Honey`. Żeby odinstalować mod, zamknij grę i usuń `GK2.Honey.dll` z folderu pluginu.

## Zakres weryfikacji

Kod skompilowano z plikiem `Assembly-CSharp.dll` obsługiwanej wersji, BepInEx i HarmonyX. Brakujące zależności Unity i LazyBear zastąpiono lokalnymi deklaracjami na potrzeby sprawdzenia kompilacji. Testy w `tests/` uruchamiają prawdziwe poprawki HarmonyX na modelu gry, z symulacją F6 i bez niej. Wymagają kompilatora C# 5 oraz bibliotek z `BepInEx/core`. Do powtórzenia testów skompiluj `src/*.cs` i `tests/*.cs` razem jako program testowy z odwołaniem do `0Harmony.dll`, drugi raz z symbolem `STOCK`. Uruchom oba programy w środowisku testowym z bibliotekami HarmonyX, na Mono z `--optimize=-inline`. Pliki testowe są wyłączone z instalatora.

To wydanie wymaga próby w grze. Model nie sprawdza faktycznych definicji uli w zasobach Unity, trasy na mapie ani rozładunku w konkretnym zapisie. Na kopii zapisu sprawdź najpierw jeden gotowy ul i wolną skrzynię. Porównaj stan miodu i wosku po powrocie ogrodnika. Następnie ustaw limit w F6 na bieżący stan i sprawdź, czy kolejny ul pozostaje gotowy.

## 0.1.1 — zbiór na zapotrzebowanie

Jeden wspólny zegar Unity (czas aktywnej rozgrywki, nie kalendarz gry), bez skanowania osobno dla każdego ogrodnika. Cykl rozpoczyna się, gdy miód **lub** wosk spadnie ściśle poniżej StartPercent (50% domyślnie). Przy aktywnym F6 używamy jego odczytów i limitów dla danego produktu. Bez limitu F6 stosujemy ustawienia HoneyTarget/WaxTarget i fizyczne zapasy we wspólnych skrzyniach winnicy; domyślnie po 100 sztuk. Zero to STOP. Nieznany odczyt blokuje zbiór. Jedna kolejka gotowych kandydatów obsługuje kolejne ule bez ponownego skanowania świata; zajęte lub niedostępne ule wracają do następnego cyklu. Twarde limity i miejsce są ponownie weryfikowane przed zbiorem, również dla produktu ubocznego. Przy dwóch produktach pełny limit jednego może zatrzymać cały zbiór. ScanMinutes można ustawić 1–60. Testy modelu obejmują próg, pauzę, współdzielony zegar oraz istniejące zabezpieczenia. Kompilację z bibliotekami gry i zachowanie w Unity należy zweryfikować na Windows; nie zmieniono pliku gry.
