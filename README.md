# Įrangos rezervavimo sistema

Klientas pasirenka įrankį, patikrina užimtumą ir pateikia rezervacijos prašymą. Vadybininkas jį patvirtina arba atmeta. Klientas sprendimą ir ankstesnes rezervacijas mato skiltyje **Mano rezervacijos**.

**Laikas užimamas iškart pateikus prašymą.** Jei vadybininkas prašymą atmeta arba klientas rezervaciją atšaukia, tą laiką vėl galima rezervuoti. Įrašas lieka istorijoje.

[Kaip paleisti](#kaip-paleisti) · [Pirmosios paskyros](#pirmosios-paskyros) · [Demonstracija](#demonstracija) · [API](#api) · [Testai](#testai)

## Sprendinio sandara

| Projektas | Paskirtis |
| --- | --- |
| [PROJEKTAS](PROJEKTAS/Program.cs) | ASP.NET Core REST API, „Identity“, EF Core ir SQL Server. Iš [wwwroot](PROJEKTAS/wwwroot/) pateikiami HTML, CSS ir „JavaScript“ failai. |
| [PROJEKTASGateway](PROJEKTASGateway/Program.cs) | YARP vartai priima naršyklės užklausas, riboja API užklausų dažnį ir persiunčia jas pagrindinei programai. |
| [PROJEKTAS.IntegrationTests](PROJEKTAS.IntegrationTests/ReservationTests.cs) | 13 integracinių testų su „xUnit“, `WebApplicationFactory` ir atskira „SQL Server LocalDB“ baze. |

```mermaid
flowchart LR
    B["Naršyklė"] -->|"HTTPS 7243"| G["YARP vartai"]
    G -->|"HTTPS 7131"| A["ASP.NET Core"]
    A -->|"EF Core"| D[("SQL Server")]
    A -->|"Švenčių datos"| H["Nager Holidays"]
    B -->|"Įrangos nuoroda"| Q["QR Server"]
```

## Kaip paleisti

Vietinei aplinkai reikia „Windows“, „Visual Studio 2022“ su ASP.NET kūrimo įrankiais ir **SQL Server Express LocalDB** (`(localdb)\MSSQLLocalDB`). Pirmą kartą atkuriant „NuGet“ paketus reikia interneto ryšio.

Projektai naudoja dvi .NET versijas.

- **API ir integraciniams testams** reikia [.NET 9 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/9.0) (`net9.0`).
- **YARP vartams** (`net8.0`) reikia .NET Runtime 8.0 ir ASP.NET Core Runtime 8.0. Abi vykdymo aplinkas galima įdiegti kartu su [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0). Jei jos jau įdiegtos, papildomo SDK nereikia.

„PowerShell“ lange gali patikrinti, kas jau įdiegta.

```powershell
dotnet --list-sdks
dotnet --list-runtimes
```

Pirmajame sąraše ieškok `9.0.x` SDK. Jei paleisi visą sistemą, antrajame turi būti `Microsoft.AspNetCore.App` ir `Microsoft.NETCore.App` įrašai su abiem versijomis – `8.0.x` ir `9.0.x`. Vien integraciniams testams vartų paleisti nereikia.

### 1. Paruošk sprendinį

Atidaryk „PowerShell“ aplanke, kuriame yra [PROJEKTAS.sln](PROJEKTAS.sln). Visas tolesnes „PowerShell“ komandas vykdyk tame pačiame aplanke.

```powershell
dotnet restore .\PROJEKTAS.sln
dotnet build .\PROJEKTAS.sln --no-restore
```

Jei nori tik paleisti [testus](#testai), gali iškart pereiti prie jų. Programos duomenų bazės ir JWT rakto testams ruošti nereikia.

### 2. Nustatyk vietinę konfigūraciją

**Šis žingsnis skirtas naujai aplinkai.** Jei programa jau veikia, palik esamą duomenų bazės jungtį ir JWT raktą. Žemiau pateiktos komandos perrašo atitinkamas vietines reikšmes.

Projekte jau yra `UserSecretsId`. „PowerShell“ lange išsaugok kūrimo aplinkos nustatymus su „User Secrets“. Paskutinę eilutę su `|` vykdyk kaip vieną komandą.

```powershell
dotnet dev-certs https --trust
$api = '.\PROJEKTAS\PROJEKTAS.csproj'
dotnet user-secrets set 'ConnectionStrings:DefaultConnection' 'Server=(localdb)\MSSQLLocalDB;Database=PROJEKTAS_Dev;Integrated Security=True;TrustServerCertificate=True' --project $api
dotnet user-secrets set 'JWT:ValidIssuer' 'Inventorius.Local' --project $api
dotnet user-secrets set 'JWT:ValidAudience' 'Inventorius.Web' --project $api
$keyBytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($keyBytes) } finally { $rng.Dispose() }
@{ 'JWT:Secret' = [Convert]::ToBase64String($keyBytes) } | ConvertTo-Json -Compress | dotnet user-secrets set --project $api
```

Raktas sugeneruojamas vietoje. Į saugyklą nekelk `secrets.json`, vietinių `appsettings*.json` failų, slaptažodžių ar žetonų.

### 3. Pritaikyk duomenų bazės migracijas

Atidaryk `PROJEKTAS.sln` per „Visual Studio“. Pasirink **Tools → NuGet Package Manager → Package Manager Console**. Šią komandą vykdyk ten, kur matai `PM>`.

```powershell
Update-Database -Project PROJEKTAS -StartupProject PROJEKTAS -Context PROJEKTASContext -Args '--environment Development'
```

Pagal pateiktą konfigūraciją EF Core sukurs arba atnaujins `PROJEKTAS_Dev`. Naujoje bazėje numatytos dvi kategorijos ir keturi įrankiai nuo `IR-001` iki `IR-004`. Pirmą kartą paleista programa sukurs trūkstamas roles.

### 4. Paleisk API ir vartus

„Visual Studio“ pasirink [API ir YARP](PROJEKTAS.slnLaunch) profilį ir spausk **F5**. Jei jo nėra, pasirink **Solution → Configure Startup Projects → Multiple startup projects**. Projektams `PROJEKTAS` ir `PROJEKTASGateway` nustatyk **Start** ir `https` profilius, testų projektui palik **None**.

Arba paleisk projektus dviejuose atskiruose „PowerShell“ languose. Pirma paleisk API.

```powershell
dotnet run --project .\PROJEKTAS\PROJEKTAS.csproj --launch-profile https
```

Antrame lange paleisk vartus.

```powershell
dotnet run --project .\PROJEKTASGateway\PROJEKTASGateway.csproj --launch-profile https
```

Kai abu projektai veikia, atidaryk [prisijungimo puslapį](https://localhost:7243/login.html). Vartai klausosi `7243` prievadu, o pagrindinė programa – `7131`.

## Pirmosios paskyros

[Registracijos puslapyje](https://localhost:7243/register.html) sukurta paskyra gauna `User` rolę. Demonstracijai patogu turėti tris atskiras paskyras su skirtingais slaptažodžiais.

| Paskyros pavyzdys | Rolė | Ką gali atlikti |
| --- | --- | --- |
| `klientas` | `User` | Peržiūrėti inventorių ir užimtumą, rezervuoti, peržiūrėti savo istoriją ir atšaukti nepasibaigusią rezervaciją. |
| `manageris` | `Manager` | Pridėti įrangą, keisti pavadinimus, peržiūrėti visų klientų prašymus ir priimti sprendimus. |
| `adminas` | `Admin` | Atlikti vadybininko veiksmus, šalinti įrangą, keisti kitų naudotojų roles, blokuoti ir atblokuoti paskyras, peržiūrėti veiksmų istoriją. |

1. Užregistruok visas tris paskyras. Sustabdyk programą su **Shift + F5** arba abiejuose terminaluose paspausk **Ctrl + C**.
2. Sprendinio aplanke per „PowerShell“ suteik pirmajai administratoriaus paskyrai teises. Jei pasirinkai kitą vardą, pakeisk paskutinį komandos žodį.

   ```powershell
   dotnet run --project .\PROJEKTAS\PROJEKTAS.csproj --launch-profile https -- --grant-admin adminas
   ```

3. Komandai pasibaigus vėl paleisk abu projektus. Prisijunk kaip `adminas`. Skiltyje **Naudotojai** prie `manageris` pasirink **Vadybininkas (Manager)** ir spausk **Keisti rolę**. Paskyrai `klientas` palik `User`.

Komanda `--grant-admin` veikia tik `Development` aplinkoje ir prideda rolę esamai paskyrai. Rezervuoti gali tik klientas. Jei paskyra turi ir `Admin` arba `Manager` rolę, mygtukas **Rezervuoti** jai nerodomas, o API atmeta rezervavimo užklausą.

## Demonstracija

1. **Klientas.** Skiltyje **Inventorius** surask `IR-001`, spausk **Rezervuoti** ir pasirink laisvą laiką ateityje, pavyzdžiui, artimiausią darbo dieną nuo 10 iki 12 val. Pateik prašymą.
2. **Vadybininkas.** Kitame naršyklės lange prisijunk kaip `manageris`. Skiltyje **Rezervacijos** patvirtink prašymą.
3. **Klientas.** Skiltyje **Mano rezervacijos** spausk **Atnaujinti sąrašą** ir patikrink, ar rezervacija patvirtinta.
4. **Laiko konfliktas.** Tam pačiam įrankiui tą pačią dieną pateik kitą prašymą nuo 11 iki 13 val. Sistema grąžins `409 Conflict` ir parodys „Šiuo laiku įranga jau rezervuota.“
5. **Atšaukimas.** Skiltyje **Mano rezervacijos** atšauk pirmąją rezervaciją. Įrašas turi likti istorijoje su būsena **Atšaukta**. Pakartok prašymą nuo 11 iki 13 val. Jei laikas vis dar laisvas, sistema priims prašymą.
6. **Administratorius.** Skiltyje **Naudotojai** peržiūrėk veiksmų istoriją ir pagal rezervacijos numerį surask pirmojo prašymo pateikimą, patvirtinimą ir atšaukimą.

## Rezervavimo taisyklės

- Pradžia turi būti ateityje, pabaiga – vėlesnė už pradžią. Laikai saugomi UTC. Atsiėmimo diena nustatoma Lietuvos laiku.
- Švenčių patikra taikoma atsiėmimo dienai. Jei įrankis paimamas anksčiau, rezervacija gali apimti šventinę dieną.
- Laiką užima ir patvirtinimo laukiantys prašymai, ir patvirtintos rezervacijos. Jei viena rezervacija baigiasi 12 val., kita gali prasidėti lygiai 12 val.
- Tiksliai pakartojus to paties kliento galiojantį prašymą, API grąžina esamą įrašą (`200`). Naujas įrašas sukuriamas su `201`. Dviem klientams tuo pat metu prašant to paties laiko, tik vienas prašymas priimamas.
- Atmetus prašymą arba atšaukus rezervaciją, laikas atsilaisvina. Atšaukiant išsaugomas `CancelledAtUtc`. Vadybininkas negali pakeisti jau priimto sprendimo.

## API

Vietinis adresas per vartus yra `https://localhost:7243`. Apsaugotoms užklausoms naudojama antraštė `Authorization: Bearer <accessToken>`. Kūrimo aplinkoje pasiekiamas [OpenAPI aprašas](https://localhost:7243/openapi/v1.json).

| Veiksmas | HTTP metodas ir kelias |
| --- | --- |
| Registracija ir prisijungimas | `POST /api/authentication/register-user` · `POST /api/authentication/login-user` |
| Sesijos atnaujinimas ir pabaiga | `POST /api/authentication/refresh-token` · `POST /api/authentication/logout` |
| Įrangos sąrašas, kategorijos ir vienas įrankis | `GET /api/equipment` · `GET /api/equipment/categories` · `GET /api/equipment/{id}` |
| Įrangos valdymas | `POST /api/equipment` · `PUT /api/equipment/{id}` · `DELETE /api/equipment/{id}` |
| Užimtumas ir naujas prašymas | `GET` arba `POST /api/equipment/{equipmentId}/reservations` |
| Savo rezervacijos atšaukimas | `DELETE /api/equipment/{equipmentId}/reservations/{id}` |
| Asmeninis ir bendras sąrašai | `GET /api/reservations/mine` · `GET /api/reservations/all` |
| Vadybininko sprendimas | `POST /api/reservations/{id}/approve` · `POST /api/reservations/{id}/reject` |
| Paskyrų administravimas | `GET /api/admin/users` · `PATCH /api/admin/users/{id}` |
| Veiksmų istorija | `GET /api/admin/events` |

Rezervacijos prašymo laukai `startsAt` ir `endsAt` priima ISO 8601 laiką su UTC poslinkiu. Prieš bandydamas pakeisk pavyzdžio datas į laisvą laiką ateityje.

```json
{
  "startsAt": "2027-01-12T10:00:00+02:00",
  "endsAt": "2027-01-12T12:00:00+02:00"
}
```

### Sesijos ir užklausų ribojimas

Penkis kartus iš eilės įvedus neteisingą esamos paskyros slaptažodį, paskyra užrakinama 10 minučių. Sėkmingai prisijungus nesėkmingų bandymų skaitiklis grąžinamas į nulį.

Prieigos žetonas galioja 10 minučių. Naršyklė laiko žetonus atmintyje, todėl iš naujo įkėlus puslapį gali tekti prisijungti dar kartą. Atnaujinant sesiją išduodama nauja žetonų pora. Duomenų bazėje saugoma atnaujinimo žetono SHA-256 maišos reikšmė. Administratoriui užblokavus paskyrą arba pakeitus jos rolę, senoji sesija nebegalioja.

YARP vartai vienam IP adresui per minutę leidžia 10 prisijungimo užklausų ir atskirai 60 kitų API užklausų. Vienu metu vartai apdoroja iki 32 API užklausų. Viršijus ribą grąžinamas `429`. Vartų atsakyme ribojimo priežastį nurodo `X-Rate-Limit-Policy`, o laukimo trukmę, kai ji žinoma, – `Retry-After`.

### Išorinės paslaugos

- [Švenčių patikra](PROJEKTAS/Services/LithuanianHolidays.cs) naudoja „Nager Holidays“ Lietuvos kalendorių. Gautos datos saugomos atmintyje 24 valandas. Jei paslauga nepasiekiama, 2026–2028 m. galima naudoti vietinį kalendorių. Jei datos patikrinti nepavyksta, API grąžina `503`. Kalendoriaus šaltinį rodo `X-Holiday-Source`.
- [QR kodo generavimas](PROJEKTAS/wwwroot/js/inventory.js) perduoda `api.qrserver.com` įrangos puslapio nuorodą, pavyzdžiui, `https://localhost:7243/inventory.html?iranga=1`. Prisijungimo žetonų nuorodoje nėra. Telefone `localhost` reiškia patį telefoną, todėl demonstracijai telefonu reikia iš jo pasiekiamo HTTPS adreso.

## Testai

Sprendinio aplanke paleisk šią „PowerShell“ komandą arba „Visual Studio“ pasirink **Test → Test Explorer → Run All Tests**.

```powershell
dotnet test .\PROJEKTAS.IntegrationTests\PROJEKTAS.IntegrationTests.csproj
```

[Testų aplinka](PROJEKTAS.IntegrationTests/ApiFixture.cs) sukuria laikiną `PROJEKTAS_Test_<GUID>` bazę, pritaiko migracijas, paruošia naudotojus ir baigusi darbą pašalina bandomąją bazę. Testai patys paleidžia API ir imituoja švenčių paslaugos atsakymus.

| Testai | Ką jie tikrina |
| --- | --- |
| 01–03 | Prieigą pagal rolę, prašymo patvirtinimą ir veiksmų istoriją. |
| 04–06 | Persidengiantį laiką, pakartotą prašymą ir gretimus intervalus. |
| 07–09 | Svetimos rezervacijos apsaugą, atšaukimo istoriją ir laiko atlaisvinimą po atmetimo. |
| 10–12 | Netinkamas datas, šventinę dieną ir du vienu metu pateiktus prašymus. |
| 13 | Senos sesijos atmetimą užblokavus ir vėl atblokavus paskyrą. |

Naršyklės veikimą, tikrąsias išorines paslaugas ir YARP ribojimą reikia patikrinti atskirai.

## Jei nepavyksta paleisti

| Požymis | Ką patikrinti |
| --- | --- |
| Nepavyksta prisijungti prie „LocalDB“ | „PowerShell“ lange vykdyk `sqllocaldb info MSSQLLocalDB`. Patikrink, ar įdiegtas „SQL Server Express LocalDB“. |
| Trūksta „Identity“ lentelių | Patikrink `ConnectionStrings:DefaultConnection` ir paleisk `Update-Database` komandą iš 3 žingsnio. |
| Vartai grąžina `502` | Patikrink, ar API paleista adresu `https://localhost:7131` ir ar vietinis HTTPS sertifikatas patikimas. |
| Gauni `401` arba `403` | Jei gavai `401`, prisijunk iš naujo. Jei gavai `403`, patikrink, ar tavo rolei leidžiamas pasirinktas veiksmas. |

Papildomai skaityk „Microsoft“ dokumentaciją apie [User Secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets), [EF Core migracijų komandas](https://learn.microsoft.com/ef/core/cli/powershell) ir [vietinius HTTPS sertifikatus](https://learn.microsoft.com/dotnet/core/tools/dotnet-dev-certs).
