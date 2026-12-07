Profile Manager for Claude
==========================

Gestisci tutti i tuoi account Claude sullo stesso computer. Apri l’account giusto, proteggi le sessioni
locali, trasferiscile su un nuovo PC e libera lo spazio che Claude occupa inutilmente. Ogni modifica
richiede la tua conferma.

Applicazione non ufficiale, sviluppata indipendentemente da Anthropic.


Funzioni
--------
- Profili: ogni profilo ha un’istanza separata di Claude Desktop con il proprio account, le chat, le
  sessioni e le impostazioni. Puoi aggiungere profili, rinominarli, cambiarne il colore ed eliminarli.
  Ogni profilo ha un collegamento sul desktop e nel menu Start («Claude <nome>»).
- Sessioni: consulta le sessioni locali di Claude Code di ogni profilo, sia della scheda Code sia del
  terminale. Puoi vedere quali verranno presto eliminate da Claude alla scadenza del periodo di
  conservazione, aprirle, esportarle o farne il backup.
- Backup e trasferimento: salva profili o singole sessioni in un file .cpm, eventualmente protetto da
  password. Ripristina un backup come nuovo profilo, all’interno di un profilo esistente o al posto di
  uno. Il trasferimento su un altro PC raccoglie i profili in un archivio e li estrae sul nuovo computer,
  anche se cambiano il nome utente o le lettere delle unità.
- Pulizia: controlla lo spazio occupato da cache, registri, vecchie versioni e vecchie sessioni di
  Claude. Seleziona gli elementi di cui vuoi liberare lo spazio.
- Diagnostica: verifica l’installazione di Claude, i collegamenti, le sessioni salvate nella cartella
  sbagliata e quelle che Claude eliminerà a breve. Il pulsante Ripara compare quando è disponibile una
  correzione. La copia del rapporto esclude la cartella personale, gli indirizzi e-mail e il nome utente.


Protezione dei dati
-------------------
- L’app non legge mai i token di accesso né le password. I dati di accesso sono inclusi solo nella copia
  completa per questo PC, che richiede una password.
- Le cartelle del profilo principale non vengono mai eliminate o spostate.
- I profili e le sessioni eliminati rimangono in quarantena per 7 giorni, durante i quali puoi
  recuperarli. Lo stesso vale per i residui di profili eliminati, i vecchi programmi di avvio, le vecchie
  cartelle di backup e le vecchie sessioni rimosse durante la pulizia. Cache, registri, file temporanei,
  vecchie versioni di Claude Code, vecchia cronologia di annullamento e vecchi backup automatici vengono
  eliminati subito. Ogni riga nella schermata di pulizia indica cosa accadrà. Per svuotare
  definitivamente la quarantena in anticipo, seleziona gli elementi eliminati conservati per
  l’annullamento e digita il loro numero.
- Finché Claude è aperto per un profilo, l’app non modifica i dati di quel profilo. Si possono pulire
  solo i vecchi file di registro. Prima chiudi Claude con il pulsante Chiudi.
- Le chat sono conservate online nel tuo account Claude. Per averne una copia su questo PC, usa
  l’esportazione ufficiale di Claude.


Requisiti
---------
- Windows 10 o 11 con Claude Desktop installato da Microsoft Store o con il programma di installazione
  autonomo. Apri Claude almeno una volta prima di aggiungere profili.
- Circa 200 MB di spazio libero per l’app, oltre allo spazio per i backup.


Primi passi
-----------
1. Chiudi Claude.
2. Avvia Profile Manager for Claude. Al primo avvio trova i profili esistenti, propone di importare
   quelli creati con i vecchi script e suggerisce una cartella per i backup.
3. Aggiungi un profilo, aprilo dal suo collegamento e accedi con l’account che vuoi usare.
4. Crea il primo backup nella scheda dedicata al backup e al trasferimento.

Puoi eseguire l’app dalla sua cartella o installarla per il tuo utente da Informazioni > Installa su
questo PC. Dopo l’installazione i collegamenti funzionano anche se sposti o elimini il file scaricato.


Dove sono conservati i file
---------------------------
- Impostazioni, elenco dei profili, cronologia delle attività e quarantena:
  %LOCALAPPDATA%\ClaudeProfileManager
- Backup: la cartella che scegli. Quella predefinita è «Claude Backups» su un’unità con spazio
  disponibile.
- I file di ogni profilo rimangono dove li conserva Claude.


Trasferimento su un nuovo PC
----------------------------
1. Sul nuovo PC installa Claude, aprilo una volta e chiudilo.
2. Installa questa app.
3. Copia il file di backup (.cpm) sul nuovo PC.
4. Aprilo con questa app. Nella scheda dedicata al backup e al trasferimento scegli il trasferimento su
   un altro PC, quindi l’estrazione.
5. Accedi a ogni profilo con l’account che usava prima.
6. Trasferisci le cartelle dei progetti oppure indicane la posizione al momento dell’estrazione.
Il trasferimento delle sessioni Cowork non è ancora stato verificato.


Licenza
-------
Profile Manager for Claude di Philip Droubi - https://github.com/Philip-Droubi
Copyright (C) 2026 Philip Droubi. Software libero e open source distribuito con la licenza GNU General
Public License, esclusivamente versione 3, con condizioni aggiuntive (sezione 7). Consulta LICENSE.txt e
NOTICE.txt. «Claude» è un marchio di Anthropic. Anthropic non sviluppa, approva o supporta questa app.

La guida utente si trova nei suggerimenti e nelle domande frequenti. Nella sezione Informazioni puoi
recuperare i backup e le sessioni eliminati per 7 giorni.
