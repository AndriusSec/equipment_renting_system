Įrangos inventorius
Žiniatinklio programa įrangai registruoti ir rasti pagal pavadinimą, inventorinį numerį arba kategoriją. Kiekvienam įrašui galima parodyti aprašymą ir QR kodą. Nuskenavus kodą gaunamas įrangos inventorinis numeris.
Projekto dalys
Dalis	Paskirtis
PROJEKTAS	ASP.NET Core REST API, paskyrų ir teisių valdymas su ASP.NET Core Identity, duomenų prieiga per Entity Framework Core. Naršyklės sąsaja yra wwwroot kataloge.
PROJEKTASGateway	YARP pagrindu sukurti API vartai priima naršyklės užklausas, riboja jų dažnį ir persiunčia jas į pagrindinį projektą.
SQL Server	Saugo įrangą, kategorijas, paskyras, roles ir atnaujinimo žetonų maišos reikšmes.
QRServer (goQR)	Paspaudus „Rodyti QR“, naršyklė per HTTPS perduoda inventorinį numerį išorinei API ir gauna QR kodo paveikslą. Šiai funkcijai reikia interneto ryšio. QR API dokumentacija


Paleidimas kitame „Windows“ kompiuteryje
1. Paruošk aplinką
- Įdiek „Visual Studio 2022“ su ASP.NET and web development darbo krūviu. Reikiamą .NET versiją rasi abiejų projektų .csproj failų lauke TargetFramework.
- Paruošk SQL Server. Vietiniam paleidimui tinka SQL Server Express LocalDB. Toliau naudojamas pavyzdys su (localdb)\MSSQLLocalDB ir atskira duomenų baze PROJEKTAS_Dev. LocalDB diegimas
- Atidaryk sprendinį „Visual Studio“. Solution Explorer lange patikrink, ar matomi abu projektai. Dešiniuoju pelės mygtuku spausk Solution → Restore NuGet Packages, tada pasirink Build → Build Solution.
2. Nustatyk duomenų bazę ir sugeneruok JWT raktą
Projekto PROJEKTAS HTTPS paleidimo profilyje (Properties/launchSettings.json) naudok aplinką Development. Šioje aplinkoje pagrindinis projektas skaito vietinius „User Secrets“. Kiekvienas kūrėjas savo kompiuteryje sugeneruoja atskirą JWT pasirašymo raktą. „User Secrets“ dokumentacija

Atidaryk Tools → NuGet Package Manager → Package Manager Console. Šiame lange vykdyk komandas iš eilės. Pirmoji išsprendžia projekto kelią, todėl komandos veikia ir atidarius konsolę sprendinio kataloge.
$apiProject = (Get-Project -Name PROJEKTAS).FullName
dotnet user-secrets set "ConnectionStrings:DefaultConnection" 'Server=(localdb)\MSSQLLocalDB;Database=PROJEKTAS_Dev;Integrated Security=True;TrustServerCertificate=True' --project "$apiProject"
Jei naudoji kitą SQL Server egzempliorių, pakeisk prisijungimo eilutę į savo. Pateiktas sertifikato nustatymas skirtas vietiniam LocalDB pavyzdžiui.

JWT raktą sugeneruok vieną kartą. Paskutinę komandą su | nukopijuok kaip vieną eilutę.
$keyBytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($keyBytes)
$rng.Dispose()
@{ 'JWT:Secret' = [Convert]::ToBase64String($keyBytes) } | ConvertTo-Json -Compress | dotnet user-secrets set --project "$apiProject"
Konsolėje turi pasirodyti Successfully saved 1 secrets to the secret store. Jei rodoma klaida apie trūkstamą UserSecretsId, paleisk dotnet user-secrets init --project "$apiProject" ir pakartok vietinių nustatymų išsaugojimą. Patikrink, ar PROJEKTAS/appsettings.json skiltyje JWT užpildyti ValidIssuer ir ValidAudience. Laukas JWT:Secret saugomas „User Secrets“.

Jei atsisiųstoje projekto kopijoje išdavėjo ir auditorijos reikšmių trūksta, vietiniam demonstravimui jas gali nustatyti toje pačioje konsolėje:
dotnet user-secrets set "JWT:ValidIssuer" "Inventorius.Local" --project "$apiProject"
dotnet user-secrets set "JWT:ValidAudience" "Inventorius.Web" --project "$apiProject"
3. Pritaikyk esamas migracijas
Toje pačioje Package Manager Console paleisk:
Update-Database -Project PROJEKTAS -StartupProject PROJEKTAS -Context PROJEKTASContext -Args '--environment Development'
Migracijos paruošia įrangos, kategorijų, Identity ir atnaujinimo žetonų lenteles. Kategorijų sąraše turi būti „Gręžimo, sukimo ir matavimo įrankiai“ ir „Pjovimo įrankiai“. Kito kompiuterio įranga ir naudotojų paskyros lieka to kompiuterio duomenų bazėje.
4. Paleisk API ir vartus kartu
1. Dešiniuoju pelės mygtuku spausk Solution → Configure Startup Projects arba atidaryk Solution Properties → Startup Project.
2. Pasirink Multiple startup projects. Projektams PROJEKTAS ir PROJEKTASGateway nustatyk veiksmą Start. Paleisk su HTTPS profiliais paspaudęs F5. Kelių projektų paleidimas
3. Naršyklėje atidaryk įrangos inventorių per vartus. Pagrindinės API vietinis adresas yra https://localhost:7131. Jei pakeitei prievadus, suderink vartų YARP paskirties adresą su pagrindinės API HTTPS adresu.
Jei naujame kompiuteryje naršyklė nepasitiki vietiniu HTTPS sertifikatu, „Developer PowerShell“ lange vykdyk dotnet dev-certs https --trust, patvirtink sistemos dialogą ir iš naujo atidaryk puslapį. HTTPS kūrimo sertifikatai
Pirmoji paskyra ir teisės
Prisijungimo puslapyje spausk Sukurti paskyrą. Vieša registracija suteikia rolę User. Viena paskyra gali turėti kelias roles.
Veiksmas	User	Manager	Admin
Peržiūrėti įrangą, ieškoti, skaityti aprašymą ir rodyti QR	✓	✓	✓
Pridėti įrangą ir keisti jos pavadinimą		✓	✓
Ištrinti įrangą			✓


Pirmajai vietinei administratoriaus paskyrai suteik teises jau po registracijos. Pavyzdyje registruotos paskyros vardas yra inventoriaus_demo. Sustabdyk abu projektus ir tame pačiame Package Manager Console lange vykdyk komandą su savo naudotojo vardu:
dotnet run --project "$apiProject" --launch-profile https -- --grant-admin inventoriaus_demo
Suteikęs rolę vėl paleisk abu projektus ir iš naujo prisijunk. Naujai išduotame prieigos žetone bus atnaujintos rolės.
Greita veikimo patikra
1. Prisijunk per vartus. Naršyklės F12 → Network lange POST /api/authentication/login-user ir GET /api/equipment turi grąžinti 200 OK. Naujoje bazėje sėkmingas atsakymas gali būti tuščias sąrašas.
2. Su Admin paskyra pridėk įrangą laisvu inventoriniu numeriu. Pasirink „Pjovimo įrankiai“. POST /api/equipment turi grąžinti 201 Created ir categoryId: 2. Išskleisk Aprašymas ir patikrink kategorijos pavadinimą.
3. Įvesk pjovimo paieškoje. Suradęs įrašą spausk Rodyti QR. Nuskenuotas numeris turi sutapti su įrangos inventoriniu numeriu.
4. Spausk Atsijungti. POST /api/authentication/logout turi grąžinti 204 No Content, o puslapis vėl parodyti prisijungimo formą.
„Postman“ užklausoms naudok vartų adresą https://localhost:7243. Apsaugotam maršrutui, pvz., GET /api/equipment/categories, pasirink Authorization → Bearer Token ir įklijuok prisijungimo atsakyme gautą accessToken.
Saugumo priemonės ir dažni atsakymai
Slaptažodžius apdoroja ASP.NET Core Identity. API tikrina JWT parašą, išdavėją, auditoriją, galiojimo laiką ir veiksmui reikalingą rolę. Naršyklė žetonus laiko atmintyje. Pasibaigus prieigos žetonui, ji bando atnaujinti žetonų porą ir vieną kartą pakartoti užklausą. Duomenų bazėje saugoma atnaujinimo žetono SHA-256 maišos reikšmė. Atsijungimas atšaukia atnaujinimo žetoną, o anksčiau išduoto prieigos žetono galiojimą riboja jo galiojimo laikas.
Atsakymas	Ką patikrinti
400 Bad Request pridedant įrangą	Ar categoryId egzistuoja? Leistinas kategorijas grąžina GET /api/equipment/categories.
401 Unauthorized	Ar pateiktas galiojantis accessToken? Jei „Postman“ rodo invalid_token ir expired, prisijunk iš naujo ir atnaujink Bearer Token reikšmę.
403 Forbidden	Ar paskyrai suteikta veiksmui reikalinga rolė? Pakeitus roles, prisijunk iš naujo.
409 Conflict	Inventorinis numeris jau naudojamas. Jo unikalumą užtikrina SQL Server indeksas.
429 Too Many Requests	Viršytas užklausų dažnio limitas. Palauk, kol atsinaujins limitas. Antraštė X-Rate-Limit-Source: gateway nurodo, kad šią užklausą apribojo vartai.
502 Bad Gateway	Patikrink, ar paleistas PROJEKTAS ir ar YARP paskirties HTTPS adresas sutampa su API adresu paleidimo žurnale.


Ši instrukcija skirta vietinei demonstracijai. Užklausų dažnio ribojimas saugo programos išteklius. Viešam diegimui apsauga nuo didelio masto DDoS taip pat planuojama tinklo arba prieglobos paslaugos lygmeniu. ASP.NET Core užklausų dažnio ribojimas