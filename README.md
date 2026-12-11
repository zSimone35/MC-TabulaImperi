# Tabula Imperi 2 · Gestore server Minecraft Java per Windows

Tabula Imperi 2 è un pannello desktop in C# e WPF per creare, avviare e gestire server Minecraft Java Edition sul tuo PC Windows. Puoi creare server Vanilla, Fabric e Paper, importare un server da ZIP o usare un JAR personalizzato.

**[Scarica l’installer per Windows](https://github.com/zSimone35/MC-TabulaImperi/releases/download/v2.1.0/MC-TabulaImperi-2.1.0-Setup-win-x64.exe)** · [Sito del progetto](https://zsimone35.github.io/MC-TabulaImperi/) · [English overview](https://zsimone35.github.io/MC-TabulaImperi/en/) · [Versioni e note di rilascio](https://github.com/zSimone35/MC-TabulaImperi/releases)

![Panoramica di un server Fabric in Tabula Imperi 2](docs/assets/panoramica.webp)

## Funzioni principali

- **Console e prestazioni.** Avvia e arresta il server, invia comandi e controlla log, CPU, memoria e giocatori connessi.
- **Mod e plugin.** Cerca su Modrinth, installa le versioni compatibili e gestisci gli aggiornamenti e le dipendenze disponibili.
- **File e configurazione.** Modifica `server.properties`, imposta la RAM, gestisci la whitelist e recupera le versioni precedenti dei file modificati con l’editor.

## Requisiti

Windows 10 o 11 a 64 bit e una versione di Java compatibile con il server Minecraft che vuoi eseguire. L’installer include il runtime .NET 10 necessario a Tabula Imperi.

## Installer Windows

Apri l’installer `MC-TabulaImperi-2.1.0-Setup-win-x64.exe` e segui le istruzioni. Troverai **Tabula Imperi** nel menu Start. Dalla libreria scegli **New server** (**Nuovo server**) per iniziare o **Import ZIP** (**Importa ZIP**) per aggiungere un server esistente.

## Compilazione

Apri PowerShell nella cartella che contiene `TabulaImperi.csproj`. Per compilare e avviare il progetto serve il .NET SDK 10 per Windows.

```powershell
dotnet build -c Release
dotnet run -c Release
```

L’interfaccia parte in inglese. Al primo avvio della versione bilingue, se la lingua di visualizzazione di Windows è italiana, una finestra chiede se passare all’italiano o mantenere l’inglese. La scelta si può cambiare senza riavviare da **App settings → Language** oppure **Impostazioni app → Lingua**, premendo il pulsante di salvataggio.

Per creare l’installer serve anche Inno Setup 6.3 o successivo. Sostituisci il percorso di `ISCC.exe` con quello della tua installazione. [Scarica Inno Setup](https://jrsoftware.org/isdl.php)

```powershell
dotnet publish .\TabulaImperi.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None
if ($LASTEXITCODE -eq 0) {
    & "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\Installer.iss
}
```

## Gestione dei server

In **I miei server** seleziona un server per aprire il pannello. **Nuovo server** guida la scelta di nome, versione Minecraft, software e cartella. Il pannello scarica il JAR ufficiale per Vanilla, Fabric o Paper oppure copia il JAR personalizzato che hai scelto. **Importa ZIP** controlla che l’archivio contenga un JAR server eseguibile e mostra versione, software, mod, pacchetti, configurazione e un elenco filtrabile dei file. Dopo **Avanti** scegli nome, cartella di destinazione, JAR e software. Le barre mostrano l’avanzamento di download, analisi ed estrazione.

Tabula Imperi rileva la versione Minecraft dal JAR e dalla console. Cerca automaticamente Java tra PATH, JAVA_HOME e le installazioni più comuni di Windows. Se Minecraft chiede di accettare la EULA, puoi leggerla e decidere dal pannello. Dopo il consenso il pannello salva la scelta e riavvia il server.

Un percorso in rosso indica una cartella non disponibile. Seleziona il server per scegliere un nuovo percorso, collegare un JAR esistente o scaricare di nuovo il JAR ufficiale con i dati salvati. Il cestino in testata offre due opzioni, rimuovere il server dalla libreria conservando i file oppure eliminare definitivamente anche la sua cartella.

La V2 importa registrazioni e associazioni dalla V1 e salva i dati dell’app in `%LOCALAPPDATA%\TabulaImperiV2`. Entrambe le versioni puntano alle cartelle server registrate. I backup dell’editor creati dalla V1 si trovano ancora nella cartella dati della V1.

## File e mod

- Apri cartelle e file con doppio clic o Invio. Nel file manager usa Ctrl+C per copiare, Ctrl+X per tagliare, Ctrl+V per incollare, F2 per rinominare e Canc per spostare nel Cestino.
- L’editor salva i file di configurazione anche con il server acceso. **Ripristina backup** carica la versione precedente nell’editor. Premi **Salva** per applicarla. Le impostazioni lette all’avvio si applicano al prossimo riavvio.
- Modrinth mostra subito i progetti per software e versione Minecraft rilevati. Il catalogo filtra per categoria, supporto server e licenza open source. **Installa** sceglie la release compatibile più recente e, quando serve, chiede conferma per le dipendenze obbligatorie. In **Installati**, la freccia di download a sinistra dell’interruttore indica un aggiornamento disponibile e lo avvia.
- Installazioni e aggiornamenti scaricati mentre il server è acceso si applicano al prossimo avvio. Per disattivare o rimuovere un JAR già operativo, ferma il server. In **Installati**, il cestino accanto alla matita elimina definitivamente il JAR dopo conferma. Le copie dei JAR sostituiti sono in `.tabula-addon-backups`.
- Se `white-list=true` in `server.properties`, in **Giocatori** puoi aggiungere o rimuovere nomi tramite il server acceso. I livelli XP appaiono per i giocatori online quando il server risponde al comando. L’app cerca il nickname su Mojang indipendentemente dalla modalità del server. Per i profili senza skin usa uno tra Steve, Alex, Ari, Sunny ed Efe, letti dal client Minecraft installato. Sugli altri sistemi usa cinque avatar pixel inclusi nel pannello.
- **Segui console** porta in fondo la vista a ogni nuova riga visibile. Puoi disattivarlo mentre leggi il log e usare **Vai in fondo** per raggiungere manualmente le righe più recenti.
- In **Configurazione → Avvio e pannello** puoi cambiare la RAM e generare `server-icon.png` a 64×64. In **Proprietà Minecraft** puoi modificare `server.properties` e colorare il testo selezionato del MOTD. L’indirizzo copiabile in **Panoramica** segue la porta configurata. Minecraft usa la nuova porta dopo il riavvio.
- Chiudere la finestra con il server attivo sposta Tabula Imperi nell’area di notifica. Il menu dell’icona contiene **Apri**, **Configurazione** e **Chiudi tutto**. Quest’ultimo invia lo stop e aspetta la terminazione di Java prima di uscire.
- **Impostazioni del client → Privacy e diagnostica** descrive il registro locale e permette di sospenderne la scrittura. **Log interfaccia** apre la cartella dei log. Si conservano il file corrente e quello precedente, con navigazione, controlli premuti, scorciatoie ed esiti. Il testo digitato nei campi resta fuori dal registro.

## Verifica

Con `java.exe`, `javac.exe` e `jar.exe` nel PATH, la verifica esegue un piccolo server Java di prova, controlla il file manager e produce schermate. Tramite rete prova Modrinth e scarica i JAR di Vanilla, Fabric e Paper in cartelle temporanee.

```powershell
& .\bin\Release\net10.0-windows\MC-TabulaImperi.exe --verifica "$env:TEMP\TabulaImperi-verifica"
```

## Grafica

Il logo e i due sfondi aggiuntivi sono in [Art](Art). ImageGen ha generato un'insegna con una torre voxel dorata su fondo trasparente, una valle alpina con fortezza e luce ramata e un portale innevato al crepuscolo. Il pannello conserva anche lo sfondo Aster.

Tabula Imperi è un progetto indipendente, senza affiliazione con Mojang o Microsoft.
