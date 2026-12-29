# ContiInTasca Portable

ContiInTasca per Android e Windows, senza server, senza API e senza database. I dati stanno sul dispositivo, in un file cifrato.

## Struttura
- `src/Core`: archivio cifrato (`Archivio/`), servizi portati da ContiInTasca (`Servizi/`), import Excel. Nessuna dipendenza da MAUI.
- `src/UI`: pagine Blazor (MudBlazor). `Services/Api/Api.cs` ha gli stessi metodi dei client HTTP originali, ma lavora in locale.
- `src/Android`: app Android (Keystore, impronta, condivisione, aggiornamento).
- `tests/Tests`: test di archivio, unione, import, aggiornamento e test originali dei servizi.
- `tools/Preview`: anteprima nel browser con dati finti. `ASPNETCORE_ENVIRONMENT=Development dotnet run --project tools/Preview` (`-- --vuoto` per il primo avvio).
- `scripts/Esporta-DatiServer.ps1`: esporta i dati da SQL Server per il passaggio.

## Come sono protetti i dati
- `archivio.dat`: AES-256-GCM. La chiave è cifrata con una chiave di Android Keystore che non esce dal telefono.
- File `.cit` (backup e scambio): AES-256-GCM con chiave derivata dalla password (PBKDF2-SHA256, 600.000 iterazioni).
- Copie automatiche di Android disattivate, schermate non catturabili, blocco con impronta o PIN del telefono.

## Unione fra due telefoni
Ogni record ha la data dell'ultima modifica: vince la più recente, le eliminazioni restano come lapidi. Ogni telefono ha un proprio intervallo di ID. Dopo l'unione `ArchivioDati.Riordina` sistema riferimenti, nomi doppi e file della banca importati due volte. Il criterio usa l'orologio dei telefoni: tenete attiva l'ora automatica.

## Compilare
`dotnet test tests/Tests` e poi `dotnet publish src/Android -f net10.0-android -c Release`.
La firma si legge da `firma/firma.props`, che non va mai in git. Non cambiare package né firma: gli aggiornamenti verrebbero rifiutati.

`dotnet publish ... -p:Autoprova=true` crea una versione solo per l'emulatore che prova le parti native senza interfaccia. Non distribuirla.

## Windows
`src/Windows`: finestra Windows Forms con le stesse schermate (`src/UI`). Chiave dell'archivio protetta da DPAPI, blocco con Windows Hello, dati in `%LOCALAPPDATA%\ContiInTascaPortable`. `scripts/pacchetto-windows.py "note"` crea lo zip e `latest-windows.json` (anche da Linux). Versione e build devono coincidere con quelle di Android.

Un push sul ramo `prova-windows` avvia l'app su un Windows di GitHub e pubblica esito e schermate nel ramo `esito-windows`.

## Sincronizzazione fra i propri dispositivi
`Sincronizzatore`: un file `.cit` in una cartella cloud scelta dal selettore del sistema. Ogni giro legge, unisce e riscrive solo se i dati sono diversi (`FotoArchivio.Impronta`). Contiene tutti i conti: non va condiviso con altri.
Su Windows si sceglie una cartella, su Android un file (le app cloud lì non offrono la scelta di una cartella). Gira all'apertura, dopo ogni modifica e all'uscita; su Android `InvioInUscita` garantisce l'invio anche ad app chiusa. Una copia al giorno in `CartellaCopie`; tornare a una copia (`ArchivioDati.TornaA`) scrive modifiche nuove, così vince anche sugli altri dispositivi.


## Grafica

Colori, caratteri e tinte dei conti: `src/UI/Services/Aspetto.cs` e `src/UI/wwwroot/css/app.css`. Icona e logo sono un rendering 3D: `python3 grafica/scena.py <cartella>` (Blender, modulo `bpy`) e poi `python3 grafica/icone.py <cartella>` rigenerano tutti i formati per Android e Windows.
