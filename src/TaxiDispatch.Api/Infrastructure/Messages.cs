using System.Text.RegularExpressions;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>
/// Translations of the API's own texts (error titles, validation messages, Excel statement headings) into the
/// user's language. The English text is the key; "{0}" marks a value that is kept (or translated through the
/// entry's word list). Applied to every ProblemDetails in Program.cs, so controllers keep writing plain English.
/// </summary>
public static partial class Messages
{
    private record Entry(string Sl, string De, string Sr, Dictionary<string, (string Sl, string De, string Sr)>[]? Args = null);

    // ride statuses and the actions of "A ride with status {0} can't be {1}"
    private static readonly Dictionary<string, (string, string, string)> RideStatuses = new()
    {
        ["ordered"] = ("naročena", "bestellt", "naručena"),
        ["assigning"] = ("vozilo ponujeno", "Auto angeboten", "vozilo ponuđeno"),
        ["deleted"] = ("izbrisana", "gelöscht", "obrisana"),
        ["assigned"] = ("dodeljena", "zugewiesen", "dodeljena"),
        ["picked_up"] = ("potnik v vozilu", "Fahrgast an Bord", "putnik u vozilu"),
        ["completed"] = ("zaključena", "abgeschlossen", "završena"),
        ["cancelled"] = ("preklicana", "storniert", "otkazana"),
        ["no_show"] = ("neprihod", "nicht erschienen", "nedolazak"),
    };
    private static readonly Dictionary<string, (string, string, string)> UniqueFields = new()
    {
        ["driver number"] = ("številka voznika", "Fahrernummer", "broj vozača"),
        ["car number"] = ("številka vozila", "Wagennummer", "broj vozila"),
        ["phone number"] = ("telefonska številka", "Telefonnummer", "broj telefona"),
        ["email"] = ("e-pošta", "E-Mail", "e-pošta"),
        ["registration"] = ("registrska številka", "Kennzeichen", "registarska oznaka"),
        ["VIN"] = ("številka šasije (VIN)", "Fahrgestellnummer (VIN)", "broj šasije (VIN)"),
        ["extension"] = ("interna številka", "Nebenstelle", "interni broj"),
        ["user name"] = ("uporabniško ime", "Benutzername", "korisničko ime"),
        ["tax number"] = ("davčna številka", "Steuernummer", "poreski broj"),
    };
    private static readonly Dictionary<string, (string, string, string)> RideActions = new()
    {
        ["assigned"] = ("dodeliti", "zugewiesen", "dodeli"),
        ["cancelled"] = ("preklicati", "storniert", "otkaže"),
        ["changed"] = ("spremeniti", "geändert", "izmeni"),
        ["completed"] = ("zaključiti", "abgeschlossen", "završi"),
        ["confirmed"] = ("potrditi", "bestätigt", "potvrdi"),
        ["deleted"] = ("izbrisati", "gelöscht", "obriše"),
        ["corrected"] = ("popraviti", "korrigiert", "ispravi"),
        ["marked as no-show"] = ("označiti kot neprihod", "als nicht erschienen markiert", "označi kao nedolazak"),
        ["marked as arrived"] = ("označiti kot prispele", "als angekommen markiert", "označi kao stigla"),
        ["picked up"] = ("označiti kot prevzete", "als abgeholt markiert", "označi kao preuzeta"),
        ["unassigned"] = ("odvzeti vozniku", "vom Fahrer gelöst", "skine sa vozača"),
    };
    // names in the polygon messages
    private static readonly Dictionary<string, (string, string, string)> PolygonNames = new()
    {
        ["Polygon"] = ("Območje", "Polygon", "Poligon"),
        ["Stand location"] = ("Lokacija postajališča", "Standplatz", "Lokacija stajališta"),
        ["Addresses"] = ("Naslovi", "Adressen", "Adrese"),
    };

    private static readonly Dictionary<string, Entry> Catalog = new()
    {
        // ASP.NET Core defaults
        ["One or more validation errors occurred."] = new("Prišlo je do ene ali več napak pri preverjanju.",
            "Ein oder mehrere Validierungsfehler sind aufgetreten.", "Došlo je do jedne ili više grešaka u proveri."),
        ["The {0} field is required."] = new("Polje {0} je obvezno.", "Das Feld {0} ist erforderlich.", "Polje {0} je obavezno."),
        ["The field {0} must be between {1} and {2}."] = new("Polje {0} mora biti med {1} in {2}.",
            "Das Feld {0} muss zwischen {1} und {2} liegen.", "Polje {0} mora biti između {1} i {2}."),
        ["The field {0} must be a string or array type with a maximum length of '{1}'."] = new("Polje {0} je lahko dolgo največ {1} znakov.",
            "Das Feld {0} darf höchstens {1} Zeichen lang sein.", "Polje {0} može imati najviše {1} znakova."),
        ["The field {0} must be a string or array type with a minimum length of '{1}'."] = new("Polje {0} mora imeti vsaj {1} znakov.",
            "Das Feld {0} muss mindestens {1} Zeichen lang sein.", "Polje {0} mora imati najmanje {1} znakova."),
        ["Bad Request"] = new("Napačna zahteva", "Ungültige Anfrage", "Neispravan zahtev"),
        ["Unauthorized"] = new("Niste prijavljeni", "Nicht angemeldet", "Niste prijavljeni"),
        ["Forbidden"] = new("Ni dovoljeno", "Nicht erlaubt", "Nije dozvoljeno"),
        ["Not Found"] = new("Ni najdeno", "Nicht gefunden", "Nije pronađeno"),
        ["Conflict"] = new("Spor", "Konflikt", "Konflikt"),
        ["An error occurred while processing your request."] = new("Pri obdelavi zahteve je prišlo do napake.",
            "Bei der Verarbeitung der Anfrage ist ein Fehler aufgetreten.", "Došlo je do greške pri obradi zahteva."),

        // database conflicts (DbConflictExceptionHandler)
        ["Changed by someone else"] = new("Medtem je spremenil nekdo drug", "Inzwischen von jemand anderem geändert", "U međuvremenu je izmenio neko drugi"),
        ["The record was changed by another user in the meantime. Reload it and try again."] = new(
            "Zapis je medtem spremenil drug uporabnik. Ponovno ga naložite in poskusite znova.",
            "Der Datensatz wurde inzwischen von einem anderen Benutzer geändert. Bitte neu laden und erneut versuchen.",
            "Zapis je u međuvremenu izmenio drugi korisnik. Ponovo ga učitajte i pokušajte opet."),
        ["This {0} is already used by another record"] = new("To vrednost (polje {0}) že uporablja drug zapis",
            "Dieser Wert (Feld {0}) wird bereits von einem anderen Datensatz verwendet",
            "Ovu vrednost (polje {0}) već koristi drugi zapis", [UniqueFields]),
        ["Duplicate value"] = new("Vrednost že obstaja", "Wert ist bereits vorhanden", "Vrednost već postoji"),
        ["Referenced record is missing or still in use"] = new("Povezani zapis manjka ali je še v uporabi",
            "Verknüpfter Datensatz fehlt oder wird noch verwendet", "Povezani zapis nedostaje ili je još u upotrebi"),
        ["Value violates a rule"] = new("Vrednost krši pravilo", "Wert verletzt eine Regel", "Vrednost krši pravilo"),

        // controllers
        ["A number belongs to a client OR a company, not both"] = new("Številka pripada stranki ALI podjetju, ne obema",
            "Eine Nummer gehört einem Kunden ODER einer Firma, nicht beiden", "Broj pripada klijentu ILI firmi, ne oboma"),
        ["A stand can't be its own backup."] = new("Postajališče ne more biti samo sebi rezerva.",
            "Ein Standplatz kann nicht sein eigener Ersatz sein.", "Stajalište ne može biti sopstvena rezerva."),
        ["A zone can't be its own backup."] = new("Cona ne more biti sama sebi rezerva.",
            "Eine Zone kann nicht ihre eigene Ersatzzone sein.", "Zona ne može biti sopstvena rezerva."),
        ["Car positions are only kept for {0} days"] = new("Položaji vozil se hranijo samo {0} dni",
            "Fahrzeugpositionen werden nur {0} Tage aufbewahrt", "Pozicije vozila se čuvaju samo {0} dana"),
        ["At most 24 hours of track"] = new("Največ 24 ur poti", "Höchstens 24 Stunden Fahrtverlauf", "Najviše 24 sata putanje"),
        ["At most 5 backup zones."] = new("Največ 5 rezervnih con.", "Höchstens 5 Ersatzzonen.", "Najviše 5 rezervnih zona."),
        ["Backup stand not found."] = new("Rezervnega postajališča ni.", "Ersatz-Standplatz nicht gefunden.", "Rezervno stajalište nije pronađeno."),
        ["Backup zone not found."] = new("Rezervne cone ni.", "Ersatzzone nicht gefunden.", "Rezervna zona nije pronađena."),
        ["Call not found"] = new("Klica ni", "Anruf nicht gefunden", "Poziv nije pronađen"),
        ["Company not found"] = new("Podjetja ni", "Firma nicht gefunden", "Firma nije pronađena"),
        ["Role not found"] = new("Vloge ni", "Rolle nicht gefunden", "Uloga nije pronađena"),
        // invoices: errors
        ["Only completed rides get an invoice"] = new("Račun dobijo samo zaključene vožnje", "Nur abgeschlossene Fahrten erhalten eine Rechnung", "Račun dobijaju samo završene vožnje"),
        ["The ride has no price: enter it before issuing the invoice"] = new("Vožnja nima cene: vnesite jo pred izdajo računa",
            "Die Fahrt hat keinen Preis: Geben Sie ihn vor der Rechnung ein", "Vožnja nema cenu: unesite je pre izdavanja računa"),
        ["Fill in the invoice settings (issuer) in System settings first"] = new("Najprej izpolnite podatke za račune (izdajatelj) v sistemskih nastavitvah",
            "Füllen Sie zuerst die Rechnungseinstellungen (Aussteller) in den Systemeinstellungen aus", "Prvo popunite podatke za račune (izdavalac) u sistemskim podešavanjima"),
        ["The logo must be a PNG or JPEG of at most 500 KB"] = new("Logotip mora biti PNG ali JPEG do 500 KB",
            "Das Logo muss ein PNG oder JPEG mit höchstens 500 KB sein", "Logo mora biti PNG ili JPEG do 500 KB"),
        // invoices: PDF
        ["Invoice"] = new("Račun", "Rechnung", "Račun"),
        ["Tax number"] = new("Davčna številka", "Steuernummer", "Poreski broj"),
        ["VAT ID"] = new("ID za DDV", "USt-IdNr.", "PDV broj"),
        ["Registration number"] = new("Matična številka", "Registernummer", "Matični broj"),
        ["Customer"] = new("Kupec", "Kunde", "Kupac"),
        ["Private customer"] = new("Fizična oseba", "Privatkunde", "Fizičko lice"),
        ["Invoice number"] = new("Številka računa", "Rechnungsnummer", "Broj računa"),
        ["Date of issue"] = new("Datum izdaje", "Rechnungsdatum", "Datum izdavanja"),
        ["Date of service"] = new("Datum storitve", "Leistungsdatum", "Datum usluge"),
        ["Due date"] = new("Rok plačila", "Fällig am", "Rok plaćanja"),
        ["Ride"] = new("Vožnja", "Fahrt", "Vožnja"),
        ["Description"] = new("Opis", "Beschreibung", "Opis"),
        ["Net"] = new("Neto", "Netto", "Neto"),
        ["VAT"] = new("DDV", "USt.", "PDV"),
        ["VAT {0} %"] = new("DDV {0} %", "USt. {0} %", "PDV {0} %"),
        ["Total"] = new("Skupaj", "Gesamt", "Ukupno"),
        ["Taxi ride"] = new("Taksi prevoz", "Taxifahrt", "Taksi prevoz"),
        ["waiting {0} min"] = new("čakanje {0} min", "Wartezeit {0} Min.", "čekanje {0} min"),
        ["Passenger"] = new("Potnik", "Fahrgast", "Putnik"),
        ["discount {0} %"] = new("popust {0} %", "Rabatt {0} %", "popust {0} %"),
        ["Driver"] = new("Voznik", "Fahrer", "Vozač"),
        ["Vehicle"] = new("Vozilo", "Fahrzeug", "Vozilo"),
        ["Total without VAT"] = new("Skupaj brez DDV", "Summe ohne USt.", "Ukupno bez PDV"),
        ["Total to pay"] = new("Za plačilo", "Zu zahlen", "Za plaćanje"),
        ["Please pay by {0}"] = new("Prosimo, plačajte do {0}", "Bitte zahlen Sie bis {0}", "Molimo platite do {0}"),
        ["Reference"] = new("Sklic", "Verwendungszweck", "Poziv na broj"),
        ["Paid"] = new("Plačano", "Bezahlt", "Plaćeno"),
        ["Paid ({0})"] = new("Plačano ({0})", "Bezahlt ({0})", "Plaćeno ({0})"),
        ["The price includes VAT."] = new("Cena vključuje DDV.", "Der Preis enthält die USt.", "Cena uključuje PDV."),
        ["Only partner users have a company"] = new("Podjetje imajo samo partnerski uporabniki",
            "Nur Partner-Benutzer haben eine Firma", "Samo partnerski korisnici imaju firmu"),
        ["Partner users need a company"] = new("Partnerski uporabnik potrebuje podjetje",
            "Partner-Benutzer brauchen eine Firma", "Partnerski korisnik mora imati firmu"),
        ["An internal partner needs an internal company"] = new("Notranji partner potrebuje notranje podjetje",
            "Ein interner Partner braucht eine interne Firma", "Interni partner mora imati internu firmu"),
        ["An external partner needs an external company"] = new("Zunanji partner potrebuje zunanje podjetje",
            "Ein externer Partner braucht eine externe Firma", "Eksterni partner mora imati eksternu firmu"),
        ["Your account is not linked to a company"] = new("Vaš račun ni povezan s podjetjem",
            "Ihr Konto ist mit keiner Firma verknüpft", "Vaš nalog nije povezan sa firmom"),
        ["You may not see rides"] = new("Ogled voženj vam ni dovoljen", "Sie dürfen keine Fahrten sehen", "Nije vam dozvoljeno da vidite vožnje"),
        ["Ride can no longer be changed online, please call"] = new("Vožnje ni več mogoče spremeniti prek spleta, pokličite nas",
            "Die Fahrt kann online nicht mehr geändert werden, bitte rufen Sie an", "Vožnja se više ne može menjati onlajn, pozovite nas"),
        ["Current password is wrong"] = new("Trenutno geslo ni pravilno", "Das aktuelle Passwort ist falsch", "Trenutna lozinka nije ispravna"),
        ["Default vehicle does not exist or is not active"] = new("Privzeto vozilo ne obstaja ali ni aktivno",
            "Das Standardfahrzeug existiert nicht oder ist nicht aktiv", "Podrazumevano vozilo ne postoji ili nije aktivno"),
        ["Photo must be a JPEG, PNG or WebP image of at most 1 MB"] = new("Fotografija mora biti slika JPEG, PNG ali WebP in velika največ 1 MB",
            "Das Foto muss ein JPEG-, PNG- oder WebP-Bild von höchstens 1 MB sein", "Fotografija mora biti JPEG, PNG ili WebP slika od najviše 1 MB"),
        ["DefaultTaxRate is required when TaxableEntity is true"] = new("Za davčnega zavezanca je privzeta stopnja DDV obvezna",
            "Für steuerpflichtige Firmen ist der Standard-Steuersatz erforderlich", "Za obveznika PDV-a podrazumevana stopa PDV-a je obavezna"),
        ["DestinationAddress is required with destination coordinates"] = new("Pri koordinatah cilja je naslov cilja obvezen",
            "Mit Zielkoordinaten ist die Zieladresse erforderlich", "Uz koordinate odredišta adresa odredišta je obavezna"),
        ["Driver does not exist, is inactive or blocked"] = new("Voznik ne obstaja, ni aktiven ali je blokiran",
            "Fahrer existiert nicht, ist inaktiv oder gesperrt", "Vozač ne postoji, nije aktivan ili je blokiran"),
        ["Give 1 to 10 choices between 1 and 1440 minutes."] = new("Vnesite od 1 do 10 izbir med 1 in 1440 minutami.",
            "Bitte 1 bis 10 Werte zwischen 1 und 1440 Minuten angeben.", "Unesite od 1 do 10 izbora između 1 i 1440 minuta."),
        ["The default must be one of the choices."] = new("Privzeta vrednost mora biti ena od izbir.",
            "Der Standardwert muss einer der Werte sein.", "Podrazumevana vrednost mora biti jedan od izbora."),
        ["Field keys are short names made of letters and digits."] = new("Ključi polj so kratka imena iz črk in številk.",
            "Feldschlüssel sind kurze Namen aus Buchstaben und Ziffern.", "Ključevi polja su kratka imena od slova i cifara."),
        ["IssuedOn must not be after ValidUntil"] = new("Datum izdaje ne sme biti po datumu veljavnosti",
            "Das Ausstellungsdatum darf nicht nach dem Ablaufdatum liegen", "Datum izdavanja ne sme biti posle datuma važenja"),
        ["Language must be en, sl, de or sr"] = new("Jezik mora biti en, sl, de ali sr", "Sprache muss en, sl, de oder sr sein",
            "Jezik mora biti en, sl, de ili sr"),
        ["Log in as an active user (Authorization: Bearer <token>)"] = new("Prijavite se kot aktiven uporabnik",
            "Bitte als aktiver Benutzer anmelden", "Prijavite se kao aktivan korisnik"),
        ["No tariff: send tariffId or set a default tariff"] = new("Ni tarife: izberite tarifo ali nastavite privzeto tarifo",
            "Kein Tarif: Tarif wählen oder einen Standardtarif festlegen", "Nema tarife: izaberite tarifu ili podesite podrazumevanu tarifu"),
        ["Only existing categories of type Driver can be assigned to a driver"] = new("Vozniku lahko dodelite le obstoječe kategorije za voznike",
            "Einem Fahrer können nur vorhandene Fahrerkategorien zugewiesen werden", "Vozaču se mogu dodeliti samo postojeće kategorije za vozače"),
        ["Only existing categories of type Vehicle can be assigned to a vehicle"] = new("Vozilu lahko dodelite le obstoječe kategorije za vozila",
            "Einem Fahrzeug können nur vorhandene Fahrzeugkategorien zugewiesen werden", "Vozilu se mogu dodeliti samo postojeće kategorije za vozila"),
        ["Passenger phone is not a valid number"] = new("Telefon potnika ni veljavna številka",
            "Die Telefonnummer des Fahrgasts ist ungültig", "Telefon putnika nije ispravan broj"),
        ["Payment type not found"] = new("Načina plačila ni", "Zahlungsart nicht gefunden", "Način plaćanja nije pronađen"),
        ["Phone has no digits"] = new("Telefonska številka nima števk", "Die Telefonnummer enthält keine Ziffern", "Broj telefona nema cifara"),
        ["Registration must have 2 to 20 letters/digits"] = new("Registrska številka mora imeti od 2 do 20 črk/številk",
            "Das Kennzeichen muss 2 bis 20 Buchstaben/Ziffern haben", "Registarska oznaka mora imati od 2 do 20 slova/cifara"),
        ["Routing is not available or no route was found"] = new("Izračun poti ni na voljo ali poti ni bilo mogoče najti",
            "Routing ist nicht verfügbar oder es wurde keine Route gefunden", "Proračun rute nije dostupan ili ruta nije pronađena"),
        ["Send both DestinationLat and DestinationLng or neither"] = new("Pošljite obe koordinati cilja ali nobene",
            "Beide Zielkoordinaten oder keine senden", "Pošaljite obe koordinate odredišta ili nijednu"),
        ["Send both PickupLat and PickupLng or neither"] = new("Pošljite obe koordinati prevzema ali nobene",
            "Beide Abholkoordinaten oder keine senden", "Pošaljite obe koordinate polaska ili nijednu"),
        ["At most 3 stops"] = new("Največ 3 postanki", "Höchstens 3 Zwischenstopps", "Najviše 3 usputne stanice"),
        ["Phone is not a valid number"] = new("Telefonska številka ni veljavna", "Die Telefonnummer ist ungültig",
            "Broj telefona nije ispravan"),
        ["A monthly amount needs the monthly payment option"] = new("Mesečni znesek zahteva možnost mesečnega plačila",
            "Ein Monatsbetrag erfordert die Option Monatszahlung", "Mesečni iznos zahteva opciju mesečnog plaćanja"),
        ["Client not found"] = new("Stranke ni", "Kunde nicht gefunden", "Klijent nije pronađen"),
        ["Colour must be 6 hex digits, e.g. D8BFD8"] = new("Barva mora imeti 6 šestnajstiških števk, npr. D8BFD8",
            "Die Farbe muss 6 Hex-Ziffern haben, z. B. D8BFD8", "Boja mora imati 6 heksadecimalnih cifara, npr. D8BFD8"),
        ["Enter the destination after the stops"] = new("Za postanki vnesite cilj", "Geben Sie nach den Zwischenstopps das Ziel ein",
            "Unesite odredište posle usputnih stanica"),
        ["Every stop needs an address"] = new("Vsak postanek potrebuje naslov", "Jeder Zwischenstopp braucht eine Adresse",
            "Svaka usputna stanica mora imati adresu"),
        ["Send both Lat and Lng of a stop or neither"] = new("Pošljite obe koordinati postanka ali nobene",
            "Beide Koordinaten eines Zwischenstopps oder keine senden", "Pošaljite obe koordinate usputne stanice ili nijednu"),
        ["via must be up to 3 points as lat,lng;lat,lng"] = new("via mora biti do 3 točke v obliki lat,lng;lat,lng",
            "via muss bis zu 3 Punkte im Format lat,lng;lat,lng sein", "via mora biti do 3 tačke u obliku lat,lng;lat,lng"),
        ["Stand not found"] = new("Postajališča ni", "Standplatz nicht gefunden", "Stajalište nije pronađeno"),
        ["The ride has no pickup coordinates"] = new("Vožnja nima koordinat prevzema", "Die Fahrt hat keine Abholkoordinaten",
            "Vožnja nema koordinate polaska"),
        ["Too many fields."] = new("Preveč polj.", "Zu viele Felder.", "Previše polja."),
        ["Too many wrong passwords. The account is locked for {0} min."] = new(
            "Preveč napačnih gesel. Račun je zaklenjen še {0} min.",
            "Zu viele falsche Passwörter. Das Konto ist für {0} Min. gesperrt.",
            "Previše pogrešnih lozinki. Nalog je zaključan još {0} min."),
        ["The login has ended. Please log in again."] = new("Prijava je potekla. Prijavite se znova.",
            "Die Anmeldung ist abgelaufen. Bitte melden Sie sich erneut an.", "Prijava je istekla. Prijavite se ponovo."),
        ["Unknown category id"] = new("Neznana kategorija", "Unbekannte Kategorie", "Nepoznata kategorija"),
        ["Vehicle does not exist, is inactive or blocked"] = new("Vozilo ne obstaja, ni aktivno ali je blokirano",
            "Fahrzeug existiert nicht, ist inaktiv oder gesperrt", "Vozilo ne postoji, nije aktivno ili je blokirano"),
        ["The car feed is down, so it is not known who is working"] = new(
            "Podatki o vozilih niso na voljo, zato ni znano, kdo dela",
            "Der Fahrzeug-Feed ist ausgefallen, daher ist nicht bekannt, wer arbeitet",
            "Podaci o vozilima nisu dostupni, pa nije poznato ko radi"),
        ["No drivers to send the message to"] = new("Ni voznikov, ki bi jim lahko poslali sporočilo",
            "Keine Fahrer, an die die Nachricht gesendet werden kann", "Nema vozača kojima bi se poslala poruka"),
        ["No running shift. Log in to a car first."] = new("Ni tekoče izmene. Najprej se prijavite v vozilo.",
            "Keine laufende Schicht. Melden Sie sich zuerst in einem Fahrzeug an.", "Nema tekuće smene. Prvo se prijavite u vozilo."),
        ["Send both Lat and Lng or neither"] = new("Pošljite obe koordinati ali nobene", "Beide Koordinaten oder keine senden",
            "Pošaljite obe koordinate ili nijednu"),
        ["Give 0 (no timeout) or 10 to 600 seconds."] = new("Vnesite 0 (brez časovne omejitve) ali od 10 do 600 sekund.",
            "Geben Sie 0 (kein Zeitlimit) oder 10 bis 600 Sekunden ein.", "Unesite 0 (bez vremenskog ograničenja) ili od 10 do 600 sekundi."),
        ["Offer not found"] =new("Ponudba ne obstaja", "Angebot nicht gefunden", "Ponuda ne postoji"),
        ["This offer is no longer open"] = new("Ta ponudba ni več odprta", "Dieses Angebot ist nicht mehr offen",
            "Ova ponuda više nije otvorena"),
        ["The shift has already ended"] =new("Izmena se je že končala", "Die Schicht ist bereits beendet", "Smena je već završena"),
        ["Write a message"] = new("Napišite sporočilo", "Schreiben Sie eine Nachricht", "Napišite poruku"),
        ["A message can have at most {0} characters"] = new("Sporočilo ima lahko največ {0} znakov",
            "Eine Nachricht darf höchstens {0} Zeichen haben", "Poruka može imati najviše {0} znakova"),
        ["At most {0} quick messages"] = new("Največ {0} hitrih sporočil", "Höchstens {0} Schnellnachrichten",
            "Najviše {0} brzih poruka"),
        ["Ride not found"] = new("Vožnje ni", "Fahrt nicht gefunden", "Vožnja nije pronađena"),
        ["Wrong phone number or password"] = new("Napačna telefonska številka ali geslo",
            "Falsche Telefonnummer oder falsches Passwort", "Pogrešan broj telefona ili lozinka"),
        ["Wrong username or password"] = new("Napačno uporabniško ime ali geslo", "Falscher Benutzername oder falsches Passwort",
            "Pogrešno korisničko ime ili lozinka"),
        ["You can't disable yourself"] = new("Sebe ne morete onemogočiti", "Sie können sich nicht selbst deaktivieren",
            "Ne možete onemogućiti sami sebe"),
        ["Zone not found"] = new("Cone ni", "Zone nicht gefunden", "Zona nije pronađena"),
        ["from and to are required, to after from, at most one year apart"] = new(
            "Od in do sta obvezna, do mora biti po od, razmik največ eno leto",
            "Von und bis sind erforderlich, bis nach von, höchstens ein Jahr Abstand",
            "Od i do su obavezni, do mora biti posle od, razmak najviše godinu dana"),
        ["from must be before to"] = new("Od mora biti pred do", "Von muss vor bis liegen", "Od mora biti pre do"),
        ["from must not be after to, and the period at most 366 days"] = new("Od ne sme biti po do, obdobje največ 366 dni",
            "Von darf nicht nach bis liegen, Zeitraum höchstens 366 Tage", "Od ne sme biti posle do, period najviše 366 dana"),
        ["month must be yyyy-MM"] = new("Mesec mora biti v obliki llll-MM", "Monat muss im Format JJJJ-MM sein", "Mesec mora biti u formatu gggg-MM"),
        ["A ride with status {0} can't be {1}"] = new("Vožnje v stanju »{0}« ni mogoče {1}.", "Eine Fahrt mit Status „{0}“ kann nicht {1} werden.",
            "Vožnja sa statusom „{0}“ ne može da se {1}.", [RideStatuses, RideActions]),
        ["Destination address not found: {0}"] = new("Naslova cilja ni mogoče najti: {0}", "Zieladresse nicht gefunden: {0}",
            "Adresa odredišta nije pronađena: {0}"),
        ["Payment type {0} can't be used by the call center"] = new("Načina plačila {0} klicni center ne more uporabiti",
            "Die Zahlungsart {0} kann die Zentrale nicht verwenden", "Način plaćanja {0} ne može da koristi call centar"),
        ["Stop address not found: {0}"] = new("Naslova postanka ni mogoče najti: {0}", "Adresse des Zwischenstopps nicht gefunden: {0}",
            "Adresa usputne stanice nije pronađena: {0}"),
        ["Pickup address not found: {0}"] = new("Naslova prevzema ni mogoče najti: {0}", "Abholadresse nicht gefunden: {0}",
            "Adresa polaska nije pronađena: {0}"),
        ["{0}: a polygon needs at least 3 corners."] = new("{0}: območje potrebuje vsaj 3 oglišča.", "{0}: Ein Polygon braucht mindestens 3 Ecken.",
            "{0}: poligon mora imati najmanje 3 temena.", [PolygonNames]),
        ["{0}: at most 2000 corners."] = new("{0}: največ 2000 oglišč.", "{0}: höchstens 2000 Ecken.", "{0}: najviše 2000 temena.", [PolygonNames]),
        ["{0}: draw the polygon on the map."] = new("{0}: narišite območje na zemljevidu.", "{0}: Bitte das Polygon auf der Karte zeichnen.",
            "{0}: nacrtajte poligon na mapi.", [PolygonNames]),
        ["{0}: every corner must be [lat, lon]."] = new("{0}: vsako oglišče mora biti [lat, lon].", "{0}: Jede Ecke muss [lat, lon] sein.",
            "{0}: svako teme mora biti [lat, lon].", [PolygonNames]),

        // rides list export (Services/Reports/RideReport)
        ["Too many rides to export (more than {0}): narrow the filters"] = new(
            "Preveč voženj za izvoz (več kot {0}): zožite iskanje", "Zu viele Fahrten für den Export (mehr als {0}): Filter eingrenzen",
            "Previše vožnji za izvoz (više od {0}): suzite pretragu"),
        ["Status"] = new("Status", "Status", "Status"),
        ["Full price €"] = new("Polna cena €", "Voller Preis €", "Puna cena €"),
        ["Discount €"] = new("Popust €", "Rabatt €", "Popust €"),
        ["Paid €"] = new("Plačano €", "Bezahlt €", "Plaćeno €"),
        ["VAT %"] = new("DDV %", "MwSt. %", "PDV %"),
        ["VAT €"] = new("DDV €", "MwSt. €", "PDV €"),
        ["Net €"] = new("Neto €", "Netto €", "Neto €"),
        ["Commission %"] = new("Provizija %", "Provision %", "Provizija %"),
        ["Commission €"] = new("Provizija €", "Provision €", "Provizija €"),
        ["monthly"] = new("mesečno", "monatlich", "mesečno"),
        ["Ordered"] = new("Naročena", "Bestellt", "Naručena"),
        ["Assigning"] = new("Ponujena", "Angeboten", "Ponuđena"),
        ["Assigned"] = new("Dodeljena", "Zugewiesen", "Dodeljena"),
        ["Picked up"] = new("Potnik v vozilu", "Fahrgast an Bord", "Putnik u vozilu"),
        ["Completed"] = new("Zaključena", "Abgeschlossen", "Završena"),
        ["Cancelled"] = new("Preklicana", "Storniert", "Otkazana"),
        ["No-show"] = new("Ni se pojavil", "Nicht erschienen", "Nije se pojavio"),
        ["Deleted"] = new("Izbrisana", "Gelöscht", "Obrisana"),

        // Excel statements (CompanyStatements)
        ["Summary"] = new("Povzetek", "Übersicht", "Pregled"),
        ["Company ride statements {0}"] = new("Pregled voženj podjetij {0}", "Fahrtenaufstellung der Firmen {0}", "Pregled vožnji firmi {0}"),
        ["Rides {0}"] = new("Vožnje {0}", "Fahrten {0}", "Vožnje {0}"),
        ["Company"] = new("Podjetje", "Firma", "Firma"),
        ["Pays monthly"] = new("Plačuje mesečno", "Zahlt monatlich", "Plaća mesečno"),
        ["Rides"] = new("Vožnje", "Fahrten", "Vožnje"),
        ["Without price"] = new("Brez cene", "Ohne Preis", "Bez cene"),
        ["Total €"] = new("Skupaj €", "Summe €", "Ukupno €"),
        ["Total"] = new("Skupaj", "Summe", "Ukupno"),
        ["Yes"] = new("Da", "Ja", "Da"),
        ["Date"] = new("Datum", "Datum", "Datum"),
        ["Time"] = new("Čas", "Uhrzeit", "Vreme"),
        ["Ride"] = new("Vožnja", "Fahrt", "Vožnja"),
        ["Client / passenger"] = new("Stranka / potnik", "Kunde / Fahrgast", "Klijent / putnik"),
        ["From"] = new("Od", "Von", "Od"),
        ["To"] = new("Do", "Nach", "Do"),
        ["Driver"] = new("Voznik", "Fahrer", "Vozač"),
        ["Vehicle"] = new("Vozilo", "Fahrzeug", "Vozilo"),
        ["Payment"] = new("Plačilo", "Zahlung", "Plaćanje"),
        ["Km"] = new("Km", "Km", "Km"),
        ["Waiting min"] = new("Čakanje min", "Wartezeit Min.", "Čekanje min"),
        ["Discount %"] = new("Popust %", "Rabatt %", "Popust %"),
        ["Signature"] = new("Podpis", "Unterschrift", "Potpis"),
        ["Price €"] = new("Cena €", "Preis €", "Cena €"),
        ["Note"] = new("Opomba", "Notiz", "Napomena"),

        // ride-end email to the company (Services/Mail)
        ["Ride #{0} – {1}"] = new("Vožnja #{0} – {1}", "Fahrt #{0} – {1}", "Vožnja #{0} – {1}"),
        ["Ride completed"] = new("Vožnja je zaključena", "Fahrt abgeschlossen", "Vožnja je završena"),
        ["The ride ordered by {0} has been completed."] = new("Vožnja za naročnika {0} je zaključena.",
            "Die von {0} bestellte Fahrt ist abgeschlossen.", "Vožnja za naručioca {0} je završena."),
        ["The ride has been completed."] = new("Vožnja je zaključena.", "Die Fahrt ist abgeschlossen.", "Vožnja je završena."),
        ["Route driven"] = new("Prevožena pot", "Gefahrene Strecke", "Pređena ruta"),
        ["Planned route (the car's track is not available)"] = new("Načrtovana pot (sled vozila ni na voljo)",
            "Geplante Route (die Spur des Fahrzeugs ist nicht verfügbar)", "Planirana ruta (trag vozila nije dostupan)"),
        ["Pickup"] = new("Prevzem", "Abholung", "Preuzimanje"),
        ["Stop {0}"] = new("Postanek {0}", "Halt {0}", "Stajanje {0}"),
        ["Destination"] = new("Cilj", "Ziel", "Odredište"),
        ["Ordered at"] = new("Naročeno", "Bestellt um", "Naručeno"),
        ["Picked up at"] = new("Potnik prevzet", "Abgeholt um", "Putnik preuzet"),
        ["Completed at"] = new("Zaključeno", "Beendet um", "Završeno"),
        ["Duration"] = new("Trajanje", "Dauer", "Trajanje"),
        ["Distance"] = new("Razdalja", "Strecke", "Razdaljina"),
        ["Full price"] = new("Polna cena", "Voller Preis", "Puna cena"),
        ["Discount"] = new("Popust", "Rabatt", "Popust"),
        ["Price"] = new("Cena", "Preis", "Cena"),
        ["Invoice {0} is attached."] = new("Račun {0} je v prilogi.", "Die Rechnung {0} ist angehängt.", "Račun {0} je u prilogu."),
        ["Thank you for riding with us."] = new("Hvala, ker se vozite z nami.", "Danke, dass Sie mit uns fahren.",
            "Hvala što se vozite sa nama."),
        ["The ride's company has no email address"] = new("Podjetje vožnje nima e-poštnega naslova",
            "Die Firma der Fahrt hat keine E-Mail-Adresse", "Firma vožnje nema imejl adresu"),
        ["Only completed rides get the ride email"] = new("E-pošto o vožnji dobijo samo zaključene vožnje",
            "Nur abgeschlossene Fahrten erhalten die Fahrt-E-Mail", "Imejl o vožnji dobijaju samo završene vožnje"),
        ["The ride has no company"] = new("Vožnja nima podjetja", "Die Fahrt hat keine Firma", "Vožnja nema firmu"),
        ["The ride has no app user"] = new("Vožnja nima uporabnika aplikacije", "Die Fahrt hat keinen App-Benutzer",
            "Vožnja nema korisnika aplikacije"),
        ["The ride's app user has no email address"] = new("Uporabnik aplikacije nima e-poštnega naslova",
            "Der App-Benutzer der Fahrt hat keine E-Mail-Adresse", "Korisnik aplikacije nema imejl adresu"),
        ["Your ride has been completed."] = new("Vaša vožnja je zaključena.", "Ihre Fahrt ist abgeschlossen.", "Vaša vožnja je završena."),
        // ride email, receipt layout + rating (user's picks)
        ["Your ride on {0} at {1}"] = new("Vaša vožnja {0} ob {1}", "Ihre Fahrt am {0} um {1}", "Vaša vožnja {0} u {1}"),
        ["Your ride on {0} at {1} – {2}"] = new("Vaša vožnja {0} ob {1} – {2}", "Ihre Fahrt am {0} um {1} – {2}", "Vaša vožnja {0} u {1} – {2}"),
        ["Ride #{0} on {1} at {2}"] = new("Vožnja #{0} {1} ob {2}", "Fahrt #{0} am {1} um {2}", "Vožnja #{0} {1} u {2}"),
        ["Ride #{0} on {1} at {2} – {3}"] = new("Vožnja #{0} {1} ob {2} – {3}", "Fahrt #{0} am {1} um {2} – {3}", "Vožnja #{0} {1} u {2} – {3}"),
        ["Thank you for riding with us, {0}."] = new("Hvala, ker ste se peljali z nami, {0}.", "Danke für Ihre Fahrt mit uns, {0}.",
            "Hvala što ste se vozili sa nama, {0}."),
        ["How was your ride?"] = new("Kako je bilo na vožnji?", "Wie war Ihre Fahrt?", "Kako je bilo na vožnji?"),
        ["Tap a star to rate the ride."] = new("Za oceno vožnje kliknite zvezdico.", "Tippen Sie auf einen Stern, um die Fahrt zu bewerten.",
            "Kliknite zvezdicu da ocenite vožnju."),
        ["Ride details"] = new("Podatki o vožnji", "Fahrtdetails", "Podaci o vožnji"),
        ["Ride number"] = new("Številka vožnje", "Fahrtnummer", "Broj vožnje"),
        ["Paid: {0}"] = new("Plačano: {0}", "Bezahlt: {0}", "Plaćeno: {0}"),
        ["Lost something?"] = new("Ste kaj pozabili?", "Etwas vergessen?", "Zaboravili ste nešto?"),
        ["Help with this ride"] = new("Pomoč pri tej vožnji", "Hilfe zu dieser Fahrt", "Pomoć za ovu vožnju"),
        ["Book a taxi"] = new("Naročite taksi", "Taxi bestellen", "Naručite taksi"),
        ["Lost item – ride #{0}"] = new("Pozabljena stvar – vožnja #{0}", "Fundsache – Fahrt #{0}", "Zaboravljena stvar – vožnja #{0}"),
        ["Ride #{0}"] = new("Vožnja #{0}", "Fahrt #{0}", "Vožnja #{0}"),
        ["This rating link is no longer valid"] = new("Povezava za oceno ni več veljavna", "Dieser Bewertungslink ist nicht mehr gültig",
            "Link za ocenu više nije važeći"),
        ["This tracking link is no longer valid"] = new("Povezava za sledenje ni več veljavna",
            "Dieser Tracking-Link ist nicht mehr gültig", "Link za praćenje više nije važeći"),
        ["The company pays this ride by invoice"] = new("To vožnjo plača podjetje z računom", "Diese Fahrt bezahlt die Firma auf Rechnung",
            "Ovu vožnju plaća firma po računu"),
        ["This payment type can't be chosen in the app"] = new("Tega načina plačila ni mogoče izbrati v aplikaciji",
            "Diese Zahlungsart kann in der App nicht gewählt werden", "Ovaj način plaćanja ne može da se izabere u aplikaciji"),
        ["Your position is not known yet"] = new("Vaš položaj še ni znan", "Ihre Position ist noch nicht bekannt", "Vaš položaj još nije poznat"),
        ["Finish the ride under way first"] = new("Najprej zaključite vožnjo, ki poteka", "Beenden Sie zuerst die laufende Fahrt",
            "Prvo završite vožnju koja je u toku"),
        ["Wait at least {0} min after arriving before reporting a no-show"] = new(
            "Po prihodu počakajte vsaj {0} min, preden javite neprihod", "Warten Sie nach der Ankunft mindestens {0} Min., bevor Sie „nicht erschienen“ melden",
            "Posle dolaska sačekajte bar {0} min pre nego što prijavite nedolazak"),
        ["No active administrator"] = new("Ni aktivnega administratorja", "Kein aktiver Administrator", "Nema aktivnog administratora"),
        ["The stands list is turned off"] = new("Seznam postajališč je izklopljen", "Die Liste der Taxistände ist ausgeschaltet", "Lista stajališta je isključena"),
        ["The zones list is turned off"] = new("Seznam con je izklopljen", "Die Liste der Zonen ist ausgeschaltet", "Lista zona je isključena"),
        ["The heat map is turned off"] = new("Toplotni zemljevid je izklopljen", "Die Heatmap ist ausgeschaltet", "Toplotna mapa je isključena"),
        ["Points must be lat,lng;lat,lng"] = new("Točke morajo biti v obliki lat,lng;lat,lng", "Punkte müssen lat,lng;lat,lng sein",
            "Tačke moraju biti u obliku lat,lng;lat,lng"),
        ["App user not found"] = new("Uporabnik aplikacije ne obstaja", "App-Benutzer nicht gefunden", "Korisnik aplikacije nije pronađen"),
        ["Enter the mail server"] = new("Vnesite poštni strežnik", "Geben Sie den Mailserver ein", "Unesite mejl server"),
        ["Enter the sender address"] = new("Vnesite naslov pošiljatelja", "Geben Sie die Absenderadresse ein", "Unesite adresu pošiljaoca"),
        ["Enter the bot token"] = new("Vnesite žeton bota", "Geben Sie das Bot-Token ein", "Unesite token bota"),
        ["Enter the phone number id"] = new("Vnesite ID telefonske številke", "Geben Sie die Telefonnummer-ID ein", "Unesite ID broja telefona"),
        ["Enter the app secret"] = new("Vnesite skrivnost aplikacije", "Geben Sie das App-Geheimnis ein", "Unesite tajnu aplikacije"),
        ["Test email"] = new("Testno sporočilo", "Test-E-Mail", "Probni imejl"),
        ["This is a test email from the taxi dispatch system. The mail server works."] = new(
            "To je testno sporočilo sistema za taksi klicni center. Poštni strežnik deluje.",
            "Dies ist eine Test-E-Mail des Taxi-Dispositionssystems. Der Mailserver funktioniert.",
            "Ovo je probni imejl sistema taksi dispečerskog centra. Mejl server radi."),
        ["Email sending is not set up on the server"] = new("Pošiljanje e-pošte na strežniku ni nastavljeno",
            "Der E-Mail-Versand ist auf dem Server nicht eingerichtet", "Slanje imejla nije podešeno na serveru"),
    };

    // templates with {n} placeholders, as regexes (longest first so the most specific wins)
    private static readonly (Regex Pattern, string Key)[] Templates = Catalog.Keys
        .Where(k => k.Contains('{'))
        .OrderByDescending(k => k.Length)
        .Select(k => (new Regex("^" + Placeholder().Replace(Regex.Escape(k).Replace(@"\{", "{"), "(.+?)") + "$", RegexOptions.Singleline), k))
        .ToArray();

    [GeneratedRegex(@"\{\d+}")]
    private static partial Regex Placeholder();

    /// <summary>The text in the given language (en, sl, de, sr); unknown texts and English come back unchanged.</summary>
    public static string T(string? text, string lang)
    {
        if (string.IsNullOrEmpty(text) || lang == Languages.Default) return text ?? "";
        if (Catalog.TryGetValue(text, out var exact)) return Pick(exact, lang);
        foreach (var (pattern, key) in Templates)
        {
            var m = pattern.Match(text);
            if (!m.Success) continue;
            var entry = Catalog[key];
            var result = Pick(entry, lang);
            for (var i = 1; i < m.Groups.Count; i++)
            {
                var value = m.Groups[i].Value;
                if (entry.Args is { } maps && i - 1 < maps.Length && maps[i - 1].TryGetValue(value, out var word))
                    value = lang switch { "sl" => word.Sl, "de" => word.De, "sr" => word.Sr, _ => value };
                result = result.Replace("{" + (i - 1) + "}", value);
            }
            return result;
        }
        return text;
    }

    /// <summary>Like <see cref="T(string?, string)"/> with the values filled into the English template first.</summary>
    public static string T(string template, string lang, params object[] args) => T(string.Format(template, args), lang);

    private static string Pick(Entry e, string lang) => lang switch { "sl" => e.Sl, "de" => e.De, "sr" => e.Sr, _ => "" };
}
