# 7 etapas. Automatiniai API testai

Testai skirti tavo vietinei projekto versijai po 6 etapo. Reikia „Windows“, .NET 9 SDK, „SQL Server Express LocalDB“ ir projekto su `InventoryEvents` migracija. Testai paleidžia API savo procese. Paleisti YARP, jungtis prie paskyrų ar keisti programos failų nereikia.

## 1. Kur įkelti aplanką

1. „Visual Studio“ lange sustabdyk programą su **Shift + F5**.
2. Dešiniuoju pelės mygtuku spausk projektą **PROJEKTAS → Open Folder in File Explorer**. Kai pamatysi `PROJEKTAS.csproj`, pakilk vienu aplanku aukščiau su **Alt + ↑**.
3. Į tą vietą perkelk iš archyvo išpakuotą **PROJEKTAS.IntegrationTests** aplanką. Jis turi būti šalia aplankų **PROJEKTAS** ir **PROJEKTASGateway**. Patikrink, kad testų aplanko viduje iškart matytum `.csproj` failą.

| Failo vieta bendrame aplanke | Paskirtis |
| --- | --- |
| `PROJEKTAS/PROJEKTAS.csproj` | Esama API |
| `PROJEKTASGateway/PROJEKTASGateway.csproj` | Esami vartai |
| `PROJEKTAS.IntegrationTests/PROJEKTAS.IntegrationTests.csproj` | Nauji testai |

Jei tavo API aplankas pavadintas kitaip, testų `.csproj` eilutėje `ProjectReference` pakeisk tik aplanko pavadinimą, kad nuoroda vestų į tikrą API projektą.

## 2. Kaip paleisti

1. „Solution Explorer“ lange dešiniuoju pelės mygtuku spausk viršutinę eilutę **Solution → Add → Existing Project…**
2. Pasirink `PROJEKTAS.IntegrationTests.csproj`. Testų projektui nereikia nustatyti „Startup Project“.
3. Spausk **Build → Build Solution**, tada **Test → Test Explorer → Run All Tests**. Pirmą kartą reikės interneto ryšio „NuGet“ paketams atkurti.
4. Tikėtinas rezultatas – 13 sėkmingų testų. Nepavykus atverk pirmą raudoną testą ir perskaityk pirmą „Error Message“ bei vidinės išimties eilutę. Kelios vienodos klaidos gali turėti vieną bendrą priežastį, pavyzdžiui, nepasiekiamą „LocalDB“.

### Paleidimas komanda

Įtraukus projektą galima naudoti ir **Tools → NuGet Package Manager → Package Manager Console**. Užtenka pasirinkti vieną paleidimo būdą.

```powershell
$testProject = (Get-Project -Name PROJEKTAS.IntegrationTests).FullName
dotnet test "$testProject" --logger "console;verbosity=normal"
```

## 3. Kaip atskirti bandomuosius duomenis

Kiekvienam paleidimui sukuriama nauja bazė `PROJEKTAS_Test_<unikalus numeris>` serveryje `(localdb)\MSSQLLocalDB`. Jai taikomos tavo projekto EF Core migracijos, sukuriamos laikinos paskyros, sugeneruojamas naujas JWT raktas. Kiekvienam rezervavimo scenarijui sukuriamas atskiras įrankis. Slaptažodžių ir JWT rakto įrašyti nereikia.

Baigus testus pašalinama tik to paleidimo sukurta bazė. Priverstinai nutraukus testų procesą laikina bazė gali likti. Nekeisk jungties į savo darbinę bazę. Pagrindinės duomenų bazės atkūrimo ar trynimo komandų vykdyti nereikia.

## 4. Ką tikrina scenarijai

| Nr. | Laukiamas rezultatas |
| --- | --- |
| 01 | Anoniminė užklausa atmetama su 401. Neteisingai rolei grąžinamas 403. Tik administratorius gauna veiksmų sąrašą. |
| 02 | Vadybininkas ir administratorius negali rezervuoti. Klientas negali pats patvirtinti prašymo. |
| 03 | Vadybininkas mato prašymą, klientas mato patvirtinimą, o administratorius – abiejų veiksmų įrašus su tuo pačiu rezervacijos numeriu. |
| 04 | Persidengiantys laikai grąžina 409 ir tekstą „Šiuo laiku įranga jau rezervuota.“ |
| 05 | Pakartojus identišką to paties kliento prašymą grąžinama jau sukurta rezervacija. |
| 06 | Kita rezervacija gali prasidėti pirmosios pabaigos momentu. |
| 07 | Kito kliento rezervacijos nėra mano sąraše. Bandymas ją atšaukti grąžina 404. |
| 08 | Atšaukimo laikas lieka istorijoje. Kitas klientas gali rezervuoti tą patį laiką. |
| 09 | Atmetimas atlaisvina laiką. Jau priimto sprendimo negalima pakeisti priešingu. |
| 10 | Praėjusi pradžia ir ne vėlesnė pabaiga grąžina 400. |
| 11 | Atsiėmimas per šventę grąžina 400. Kalendoriaus HTTP atsakymą pateikia testinis kodas. |
| 12 | Kartu išsiuntus du prašymus tikimasi vieno 201 ir vieno 409. Užimtumo sąraše turi būti viena rezervacija. |
| 13 | Užblokavus ir vėl atblokavus paskyrą senas prieigos žetonas nebepriimamas. |

Šie testai apima API, „Identity“, JWT ir SQL Server sąveiką. Naršyklės sąsają, vartų apkrovos ribojimą bei išorinių paslaugų pasiekiamumą tikrink atskirai. 12 scenarijus patikrina vieną lygiagrečių užklausų porą.

## 5. Jei nepavyksta paleisti

- **Trūksta LocalDB.** „Visual Studio Installer“ atidaryk **Modify → Individual components** ir paieškoje įrašyk „LocalDB“. Įdiek „SQL Server Express LocalDB“. Vietines instancijas gali patikrinti komanda `sqllocaldb info`.
- **Nerastas projektas.** Patikrink lentelėje parodytus aplankus ir `ProjectReference` kelią.
- **Trūksta InventoryEvents arba nesutampa migracijos.** Naudok savo vietinį API su 6 etapo pakeitimais. Aplanke `PROJEKTAS/Migrations` turi būti veiksmų istorijos migracija ir atnaujintas `PROJEKTASContextModelSnapshot.cs`.
- **Nepavyko atkurti paketų.** Patikrink, ar „NuGet“ šaltiniuose įjungtas „nuget.org“. Testų projektas pritaikytas API naudojamam .NET 9.

Jei „Git“ seka tik aplanką `PROJEKTAS`, šalia esantis testų projektas į tą pačią repozitoriją savaime nepateks. Tai svarbu prieš perduodant sprendinį kitam žmogui.
