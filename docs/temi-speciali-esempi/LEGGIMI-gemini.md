# Come chiedere a Gemini le immagini di un set speciale di Ripieno

Questo file serve a far disegnare a Gemini un nuovo «set speciale», cioè sfondo, tastiere, pedaliera e registri
fatti con le sue immagini. Così Ripieno può ritagliare i pezzi senza ripulire niente a mano. Le regole vengono da
quello che non ha funzionato con «Noce scuro intagliato» e «Noce gotico» (dicembre 2026).

Le immagini sono **quattro**, e ognuna va chiesta **in una conversazione nuova** (Gemini tende a ripetere i difetti
dell'immagine precedente). Usa sempre lo stesso stile: incolla il blocco «Stile comune» in ogni richiesta.

---

## Regole che valgono per tutte le immagini

1. **Solo l'oggetto.** Niente finestra di programma, barra in alto, barra di stato, cornice di schermo, mani,
   persone, stanza, chiesa sullo sfondo.
2. **Vista frontale piatta**, come una foto fatta da lontano col teleobiettivo. Niente prospettiva forte o grandangolo,
   niente inclinazione: le linee verticali restano verticali e quelle orizzontali orizzontali.
3. **Luce uniforme e morbida dall'alto**, senza riflessi forti, macchie di luce o ombre lunghe che tagliano i pezzi.
4. **Nessuna scritta da nessuna parte**: niente nomi sui registri, sulle targhe, sulle tastiere, niente firme o
   loghi. Le scritte le mette Ripieno.
5. **Risoluzione più alta possibile**: chiedi l'immagine grande, in orizzontale. Un tasto largo 9 pixel nell'immagine
   viene sfocato quando lo ingrandisco: più l'oggetto riempie l'immagine e meglio è.
6. **Pezzi tutti uguali**: ogni tasto bianco uguale agli altri, ogni tasto nero uguale agli altri, ogni pedale uguale.
   Bordi dritti e netti, fughe dritte, niente pezzi storti, spaccati o consumati in modo diverso.

---

## Stile comune (da incollare in ogni richiesta)

Scegli tu legno, colori e decorazioni. Esempio:

> Stile: consolle d'organo a canne di chiesa, mobile in **[noce scuro / rovere chiaro / mogano / ebano…]** con
> **[intagli gotici / lesene classiche / linee semplici…]**, pomelli dei registri in **[porcellana bianca con orlo
> d'ottone / legno tornito / avorio…]**, tastiere in **[avorio ed ebano / bosso ed ebano…]**, pedaliera in
> **[acero / rovere…]**. Fotografia realistica, luce morbida e uniforme dall'alto, vista frontale perfettamente
> dritta e piatta (teleobiettivo, nessuna prospettiva), alta risoluzione, formato orizzontale. Nessuna scritta,
> nessun testo, nessun logo in tutta l'immagine.

---

## Immagine 1: lo sfondo VUOTO

Da questa Ripieno prende il mobile: i pannelli di legno ai lati, dove vanno i registri, la cornice intagliata, il
leggio, il vano scuro delle tastiere, la parete sotto le tastiere e il vano dei pedali. **Deve essere vuoto**: le
tastiere, i pedali e i registri li aggiunge Ripieno sopra.

> [Stile comune]
>
> Disegna il mobile di una consolle d'organo visto esattamente di fronte, **completamente vuoto**:
> - a sinistra e a destra due grandi pannelli di legno lisci, uguali e simmetrici, dentro una cornice intagliata
>   che gira lungo i bordi esterni e in alto. **Nei pannelli non ci deve essere nessun pomello, nessun registro,
>   nessuna targa**: solo legno;
> - al centro, dall'alto in basso: un leggio (asse di legno vuota, niente spartiti), poi un **vano scuro rettangolare
>   vuoto** dove andranno le tastiere (**senza tastiere**), poi un'asse di legno liscia sotto il vano (dove vanno le
>   ginocchia, **senza pedali d'espressione né pistoni**), poi in basso il **pavimento del vano dei pedali, vuoto**
>   (**senza pedaliera**), chiuso davanti da un listone di legno;
> - il mobile riempie tutta l'immagine, da bordo a bordo, simmetrico tra destra e sinistra.
>
> Non disegnare tasti, pedali, pomelli, pedali d'espressione, pistoni, scritte o targhe.

### Il modo più sicuro: dargli l'esempio da ridipingere

Gemini capisce meglio un'immagine che una descrizione. Caricagli
`sfondo-vuoto-esempio.jpg` (lo sfondo del Noce gotico già ripulito: è esattamente quello
che serve) e scrivi:

> [Stile comune]
>
> Ridipingi questa immagine nel nuovo stile, **mantenendo esattamente la stessa disposizione e le stesse
> proporzioni**: due pannelli di legno lisci ai lati con la cornice intagliata, al centro il leggio vuoto, il vano
> scuro delle tastiere vuoto, l'asse sotto le tastiere, il pavimento dei pedali vuoto e il listone davanti. Cambia
> solo il legno, gli intagli e i colori. Non aggiungere tastiere, pedali, pomelli, pedaletti, scritte o targhe:
> le zone vuote devono restare vuote.

Se non capisce quali zone devono restare vuote, mostragli anche
`sfondo-vuoto-spiegato.jpg` (la stessa immagine con le zone colorate e i nomi) e scrivi
«questa è solo la spiegazione delle zone: non copiare i colori né le scritte».

**Controlla prima di tenerla:** se Gemini ha messo comunque tasti, pedali o pomelli, chiediglielo di nuovo con
«togli X, lascia il legno liscio». Se proprio non ci riesce va bene lo stesso: li cancello io con lo script, come
per il Noce gotico, ma viene meno pulito.

---

## Immagine 2: tastiere e pedaliera

Da questa Ripieno taglia un tasto bianco, un tasto nero, la guancia di fianco alle tastiere, il listello sotto ogni
tastiera, un pedale naturale e un pedale diesis.

> [Stile comune]
>
> Disegna solo le tastiere e la pedaliera di un organo, viste esattamente di fronte e dall'alto quanto basta per vedere
> bene i tasti:
> - **due o tre tastiere**, una sopra l'altra a gradini, ognuna con le **guance di legno ai due lati**. I tasti neri
>   sono disposti come su un pianoforte vero: **gruppi alterni di 2 e di 3 tasti neri**, con due tasti bianchi
>   senza nero in mezzo (Mi-Fa e Si-Do). Tasti bianchi tutti uguali con fughe sottili e dritte, tasti neri tutti
>   uguali, stretti, con i bordi netti;
> - sotto, una **pedaliera dritta (non a ventaglio, non concava)** di 30-32 pedali: pedali lunghi di legno chiaro
>   tutti paralleli e uguali, e sopra di loro i pedali diesis scuri e più corti, a **gruppi alterni di 2 e di 3**
>   come i tasti neri, con lo spazio vuoto dove manca il diesis (Mi-Fa e Si-Do);
> - le tastiere e la pedaliera più grandi possibile nell'immagine, sfondo scuro uniforme intorno;
> - niente mani, niente scritte sui tasti, niente spartiti, niente pistoni.

**Controlla prima di tenerla:** conta i gruppi dei tasti neri (2, 3, 2, 3… e mai 4 di fila) e guarda che i pedali
siano dritti e paralleli. In questo Gemini sbaglia spesso: se succede, chiediglielo di nuovo citando l'errore.

---

## Immagine 3: un registro e la targa vuota

> [Stile comune]
>
> Disegna, su sfondo di legno liscio e uniforme dello stesso mobile, visti esattamente di fronte e molto grandi:
> - **un solo pomello di registro tirato fuori**, rotondo, **senza nessuna scritta sulla faccia** (faccia liscia e
>   pulita);
> - accanto, **lo stesso pomello spinto dentro** (più vicino al legno, un po' più in ombra), anche questo senza
>   scritte;
> - sotto, **una targa d'ottone vuota** per il nome della divisione (rettangolare, con una vite a ogni estremità),
>   **senza scritte**.
>
> I tre oggetti ben separati tra loro, con il legno visibile intorno.

---

## Immagine 4 (facoltativa): il registro inclinato

Serve solo se vogliamo i registri inclinati (quelli di sinistra guardano a sinistra, quelli di destra a destra: si
vede un po' di gambo, che si allunga quando il registro è inserito). Senza questa immagine Ripieno li ricava dal
pomello dell'immagine 3.

> [Stile comune]
>
> Disegna, su sfondo uniforme verde acceso (#00FF00) da poter ritagliare, molto grande e senza scritte:
> - **un pomello di registro visto di tre quarti**: ruotato di circa 30 gradi verso sinistra, così la faccia
>   rotonda diventa un ovale e si vede lo spessore del bordo sul lato destro;
> - accanto, separato, **il gambo da solo**: un cilindro di legno scuro (ebano) lucido visto di lato, orizzontale,
>   lungo circa quanto il diametro del pomello e spesso circa metà, con un riflesso di luce lungo la parte alta;
> - stessa luce dall'alto, nessuna ombra sul fondo verde.

Ripieno allunga il gambo (corto se il registro è escluso, lungo se è inserito) e capovolge il pomello per il pannello
di destra.

---

## Quando le immagini sono pronte

Salvale con nomi chiari (per esempio `sfondo.jpg`, `tastiere.jpg`, `registri.jpg`, `registro-inclinato.png`) in una
cartella e dimmi dove sono. Io le misuro, taglio i pezzi, scrivo il `theme.json` del set e ti faccio vedere l'immagine
di Gemini e quella di Ripieno affiancate prima di tenerle.
