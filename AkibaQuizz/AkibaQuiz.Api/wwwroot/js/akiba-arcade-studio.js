import {renderStudioReview} from "./akiba-studio-review.js";

// Local checks are guidance only; the server remains the publication authority.
export function arcadeIssues(request, settings){
    const issues=[];
    const issue=(message,section,target)=>issues.push({message,section,target});
    if(request.name.length<2||request.name.length>200)
        issue("Le nom du quiz doit contenir de 2 à 200 caractères.","settings","gameName");
    const min=Number(settings.minimum),max=Number(settings.maximum);
    if(!Number.isInteger(min)||min<2||min>8)issue("Choisir un minimum de 2 à 8 joueurs.","settings","gameMinimumPlayers");
    if(!Number.isInteger(max)||max<2||max>8||max<min)issue("Le maximum doit être compris entre 2 et 8 et supérieur ou égal au minimum.","settings","gameMaximumPlayers");
    const time=Number(settings.time);
    if(settings.time!==""&&(!Number.isInteger(time)||time<1||time>2147483647))
        issue("La durée doit être un nombre entier positif de secondes, ou être vide.","settings","gameSessionTime");
    if(!request.rounds.length)issue("Le quiz doit contenir au moins une manche.","rounds","gameRounds");
    for(const round of request.rounds){
        if(!round.questions.length)issue("La manche "+round.position+" est vide.","rounds","gameRounds");
        const seen=new Set();
        for(const q of round.questions){
            const key=q.idQCMQuestion!=null?"QCM:"+q.idQCMQuestion:"QA:"+q.idQuestionAnswer;
            if(seen.has(key))issue("Question dupliquée dans la manche "+round.position+".","rounds","gameRounds");
            seen.add(key);
        }
    }
    return issues;
}
export function normalizeSection(section, saved){return ["settings","rounds","controls"].includes(section)?section:saved?"rounds":"settings";}
export function savedRedirect(url,section,base){const target=new URL(url,base);if(target.origin!==new URL(base).origin)throw Error("URL de retour invalide.");target.searchParams.set("section",section);return target.href;}
export function reviewAllowed(saved,dirty,issues){return Boolean(saved&&!dirty&&!issues.length);}
if(typeof document!=="undefined"){
    (() => {
        "use strict";

        // =====================================================
        // 1. INITIALISATION
        // =====================================================

        const root=document.getElementById("akiba-game-editor");
        if(!root)return;
        const container = document.getElementById("gameRounds");
        const roundTemplate = document.getElementById("roundTemplate");
        const questionTemplate = document.getElementById("questionTemplate");

        const addRoundButton = document.getElementById("addRound");
        const gameName = document.getElementById("gameName");

        const gameRoundCount =
            document.getElementById("gameRoundCount");

        const gameQuestionCount =
            document.getElementById("gameQuestionCount");

        const gameQcmCount =
            document.getElementById("gameQcmCount");

        const saveForm = document.getElementById("saveGameForm");
        const saveButton = document.getElementById("saveGameButton");
        const payloadInput = document.getElementById("gamePayload");
        const feedback = document.getElementById("saveGameFeedback");
        const byId=id=>document.getElementById(id);
        const tabs=[...root.querySelectorAll("[data-arcade-tab]")];
        const host=byId("arcade-review");
        const panels=["settings","rounds","controls"].map(x=>byId("arcade-"+x));
        const revalidate=byId("arcade-revalidate");
        const settings=()=>({minimum:byId("gameMinimumPlayers").value,maximum:byId("gameMaximumPlayers").value,time:byId("gameSessionTime").validity?.badInput?"invalid":byId("gameSessionTime").value});
        let active="settings",baseline=null,busy=false,allowLeave=false;
        function signature(){
            // Raw values and stable ordered references also represent incomplete input.
            return JSON.stringify([gameName.value,settings(),getRounds().map(r=>getQuestions(r).map(q=>[q.dataset.type,q.dataset.questionId]))]);
        }
        const dirty=()=>baseline!==null&&signature()!==baseline;
        function updateStatus(){
            byId("arcade-title").textContent=gameName.value.trim()||"Nouveau quiz";
            byId("arcade-dirty").textContent=dirty()?"Modifications non enregistrées":root.dataset.id?"Enregistré":"À enregistrer";
            byId("arcade-status").textContent=root.dataset.id?"Brouillon r"+root.dataset.revision:"Nouveau brouillon";
        }
        function setBusy(value){
            busy=value;saveButton.disabled=value;revalidate.disabled=value;
            for(const tab of tabs)tab.disabled=value;
            for(const panel of panels.slice(0,2))panel.inert=value;
        }
        function localIssues(){
            try{return arcadeIssues(buildGameRequest(),settings());}
            catch(e){return [{message:e.message,section:"rounds",target:"gameRounds"}];}
        }
        function node(tag,text,cls){const n=document.createElement(tag);if(text)n.textContent=text;if(cls)n.className=cls;return n;}
        async function review(){
            if(busy)return;
            host.replaceChildren();
            const issues=localIssues();
            if(!reviewAllowed(root.dataset.id,dirty(),issues)){
                const card=node("section",null,"gs-form-card");
                card.append(node("h3",issues.length?"Corrections à apporter":"Enregistrer avant de valider"));
                card.append(node("p","Contrôles locaux uniquement. La publication officielle nécessite un brouillon enregistré.","gs-muted"));
                for(const issue of issues){
                    const row=node("div",null,"gs-issue gs-issue-error");
                    row.append(node("p",issue.message));
                    const b=node("button","Corriger","btn btn-sm btn-outline-primary");b.type="button";
                    b.onclick=()=>navigate(issue.section,issue.target);
                    row.append(b);card.append(row);
                }
                if(!issues.length){const b=node("button","Enregistrer le quiz","btn btn-primary");b.type="button";b.onclick=()=>saveForm.requestSubmit();card.append(b);}
                host.append(card);return;
            }
            setBusy(true);
            try{await renderStudioReview(root,host,navigate,saveForm.querySelector('[name="__RequestVerificationToken"]').value,setBusy);}
            finally{setBusy(false);}
        }
        async function navigate(section,target,questionRef){
            if(busy)return;
            active=normalizeSection(section,Boolean(root.dataset.id));
            for(const panel of panels)panel.hidden=panel.id!=="arcade-"+active;
            for(const tab of tabs)tab.setAttribute("aria-pressed",String(tab.dataset.arcadeTab===active));
            const advice={settings:"Définissez le nom, les joueurs et la durée.",rounds:"Organisez les manches et ajoutez les questions dans l’ordre souhaité.",controls:"Contrôlez le brouillon enregistré et publiez une version officielle."};
            byId("arcade-advice").textContent=advice[active];
            byId("arcade-guide").href=root.dataset.guide+(active==="controls"?"#arcade-publication":"#arcade");
            const url=new URL(location.href);url.searchParams.set("section",active);history.replaceState(null,"",url);
            if(active==="controls")await review();else host.replaceChildren();
            if(target){const question=questionRef&&getRounds().flatMap(getQuestions).find(q=>q.dataset.type+":"+q.dataset.questionId===questionRef);const element=question||byId(target);if(element){if(!element.matches("input,button,select,textarea,a,[tabindex]"))element.tabIndex=-1;element.focus();element.scrollIntoView({block:"nearest"});}}
        }
        for(const tab of tabs)tab.addEventListener("click",()=>navigate(tab.dataset.arcadeTab));
        revalidate.addEventListener("click",review);
        for(const id of ["gameMinimumPlayers","gameMaximumPlayers","gameSessionTime"])byId(id).addEventListener("input",()=>{updateStatus();clearMessage();});
        window.addEventListener("beforeunload",event=>{if(!allowLeave&&(dirty()||busy)){event.preventDefault();event.returnValue="";}});


        const requiredElements = {
            container,
            roundTemplate,
            questionTemplate,
            addRoundButton,
            gameName,
            saveForm,
            saveButton,
            payloadInput,
            feedback
        };

        for (const [name, element] of Object.entries(requiredElements)) {
            if (!element) {
                console.error(
                    `GameEditor : élément HTML manquant : ${name}`
                );
                return;
            }
        }

        // =====================================================
        // 2. ACCÈS AUX MANCHES ET QUESTIONS
        // =====================================================

        function getRounds() {
            return [...container.children]
                .filter(element =>
                    element.classList.contains("game-round")
                );
        }

        function getQuestionList(round) {
            return round.querySelector(".round-question-list");
        }

        function getQuestions(round) {
            const list = getQuestionList(round);

            if (!list) {
                throw new Error(
                    "Une manche ne possède pas de liste de questions."
                );
            }

            return [...list.children]
                .filter(element =>
                    element.classList.contains("game-question")
                );
        }

        // =====================================================
        // 3. GESTION DES MESSAGES
        // =====================================================

        function showError(message) {

            feedback.textContent = message;

            feedback.className =
                "akiba-alert akiba-alert-danger mb-3";
        }

        function clearMessage() {

            feedback.textContent = "";

            feedback.className = "mb-3";
        }

        function showSuccess(message) {

            feedback.textContent = message;

            feedback.className =
                "akiba-alert akiba-alert-success mb-3";
        }

        // =====================================================
        // 4. CONSTRUCTION DU SAVE GAME REQUEST
        // =====================================================

        function buildGameRequest() {
            const rounds = getRounds();

            return {
                name: gameName.value.trim(),

                rounds: rounds.map((round, roundIndex) => {
                    const questions = getQuestions(round);

                    return {
                        position: roundIndex + 1,

                        questions: questions.map(
                            (question, questionIndex) => {

                                const type = question.dataset.type;

                                const questionId = Number(
                                    question.dataset.questionId
                                );

                                if (
                                    !Number.isSafeInteger(questionId) ||
                                    questionId <= 0
                                ) {
                                    throw new Error(
                                        `Identifiant invalide : ` +
                                        `manche ${roundIndex + 1}, ` +
                                        `question ${questionIndex + 1}.`
                                    );
                                }

                                const entry = {
                                    position: questionIndex + 1
                                };

                                if (type === "QuestionAnswer") {
                                    entry.idQuestionAnswer = questionId;
                                }
                                else if (type === "QCM") {
                                    entry.idQCMQuestion = questionId;
                                }
                                else {
                                    throw new Error(
                                        `Type de question inconnu : ${type}`
                                    );
                                }

                                return entry;
                            }
                        )
                    };
                })
            };
        }

        // =====================================================
        // 5. ACTUALISATION DE L'INTERFACE
        // =====================================================

        function refresh() {

            const rounds = getRounds();

            let questionCount = 0;
            let qcmCount = 0;

            rounds.forEach((round, roundIndex) => {

                const questions = getQuestions(round);

                questionCount += questions.length;

                qcmCount += questions.filter(
                    question => question.dataset.type === "QCM"
                ).length;

                round.querySelector(".round-title")
                    .textContent = `Manche ${roundIndex + 1}`;

                round.querySelector(".round-count")
                    .textContent = `${questions.length} question(s)`;

                round.querySelector('[data-action="up-round"]')
                    .disabled = roundIndex === 0;

                round.querySelector('[data-action="down-round"]')
                    .disabled = roundIndex === rounds.length - 1;

                round.querySelector('[data-action="remove-round"]')
                    .disabled =
                    rounds.length <= 1 ||
                    questions.length > 0;

                questions.forEach((question, questionIndex) => {

                    question.querySelector(".question-number")
                        .textContent = `${questionIndex + 1}.`;

                    question.querySelector(
                        '[data-action="up-question"]'
                    ).disabled = questionIndex === 0;

                    question.querySelector(
                        '[data-action="down-question"]'
                    ).disabled =
                        questionIndex === questions.length - 1;
                });
            });

            const formatter = new Intl.NumberFormat("fr-FR");

            gameRoundCount.textContent =
                formatter.format(rounds.length);

            gameQuestionCount.textContent =
                formatter.format(questionCount);

            gameQcmCount.textContent =
                formatter.format(qcmCount);
            updateStatus();
        }

        // =====================================================
        // 6. AJOUT D'UNE MANCHE
        // =====================================================

        addRoundButton.addEventListener("click", () => {
            const newRound = roundTemplate.content
                .firstElementChild
                .cloneNode(true);

            container.appendChild(newRound);

            refresh();
            clearMessage();
        });

        // =====================================================
        // 7. MODIFICATION DU NOM DU GAME
        // =====================================================

        gameName.addEventListener("input", () => {
            refresh();
            clearMessage();
        });

        // =====================================================
        // 8. ACTIONS SUR LES MANCHES ET QUESTIONS
        // =====================================================

        const pickerDialog =
            document.getElementById("gameQuestionDialog");

        const pickerText =
            document.getElementById("pickerText");

        const pickerKind =
            document.getElementById("pickerKind");

        const pickerCategory =
            document.getElementById("pickerCategory");

        const pickerTagAutocomplete =
            document.getElementById(
                "game-tag-autocomplete"
            );
        if (!pickerTagAutocomplete) {

            console.error(
                "GameEditor : sélecteur de tags introuvable."
            );

            return;
        }
        const pickerStatus =
            document.getElementById("pickerStatus");

        const pickerResults =
            document.getElementById("pickerResults");

        const pickerPrevious =
            document.getElementById("pickerPrevious");

        const pickerNext =
            document.getElementById("pickerNext");

        const pickerPageLabel =
            document.getElementById("pickerPageLabel");

        let targetRound = null;
        let pickerPage = 1;
        let pickerTotalPages = 0;
        let pickerAbort = null;
        let searchTimer = null;

        function getPickerTagId() {

            const field = pickerTagAutocomplete.querySelector(
                'input[type="hidden"][name="TagId"]'
            );

            return field?.value ?? "";
        }


        function cancelPickerSearch() {

            if (searchTimer !== null) {

                clearTimeout(searchTimer);

                searchTimer = null;
            }

            if (pickerAbort !== null) {

                pickerAbort.abort();

                pickerAbort = null;
            }
        }


        function clearPickerResults() {

            pickerResults.replaceChildren();

            pickerPrevious.disabled = true;

            pickerNext.disabled = true;

            pickerPageLabel.textContent = "";
        }

        function openQuestionPicker(round) {
            targetRound = round;
            pickerPage = 1;

            pickerDialog.showModal();
            pickerText.focus();

            loadQuestionPage();
        }

        async function loadQuestionPage() {

            // ========================================
            // 1. ANNULATION DE LA RECHERCHE PRECEDENTE
            // ========================================

            cancelPickerSearch();

            if (!pickerDialog.open) {
                return;
            }

            const request = new AbortController();

            pickerAbort = request;

            const requestedPage = pickerPage;

            const isCurrentRequest = () =>
                pickerAbort === request &&
                !request.signal.aborted &&
                pickerDialog.open;


            // ========================================
            // 2. CONSTRUCTION DES FILTRES
            // ========================================

            const parameters = new URLSearchParams({
                Kind: pickerKind.value,
                Page: String(requestedPage),
                PageSize: "25"
            });

            const text = pickerText.value.trim();

            if (text) {

                parameters.set("Text", text);
            }

            if (pickerCategory.value) {

                parameters.set(
                    "CategoryId",
                    pickerCategory.value
                );
            }

            const tagId = getPickerTagId();

            if (tagId) {

                parameters.set("TagId", tagId);
            }


            // ========================================
            // 3. ETAT DE CHARGEMENT
            // ========================================

            clearPickerResults();

            pickerStatus.textContent =
                "Recherche en cours...";


            try {

                // ====================================
                // 4. REQUETE HTTP
                // ====================================

                const url = new URL(
                    pickerDialog.dataset.searchUrl,
                    window.location.origin
                );

                parameters.forEach((value, key) => {

                    url.searchParams.set(key, value);
                });

                const response = await fetch(url, {

                    method: "GET",

                    credentials: "same-origin",

                    cache: "no-store",

                    headers: {
                        Accept: "application/json"
                    },

                    signal: request.signal
                });


                // Une autre recherche a pu être lancée
                // pendant la réception de la réponse.

                if (!isCurrentRequest()) {
                    return;
                }

                if (!response.ok) {

                    throw new Error(
                        `La recherche a échoué : HTTP ${response.status}`
                    );
                }

                const result = await response.json();

                if (!isCurrentRequest()) {
                    return;
                }

                if (!Array.isArray(result.items)) {

                    throw new Error(
                        "Le contrat de recherche est invalide."
                    );
                }


                // ====================================
                // 5. PAGINATION
                // ====================================

                pickerTotalPages = result.totalPages;

                pickerStatus.textContent =
                    `${result.totalCount} question(s) trouvée(s)`;

                pickerPageLabel.textContent =
                    `Page ${requestedPage} / ` +
                    `${Math.max(1, pickerTotalPages)}`;

                pickerPrevious.disabled =
                    requestedPage <= 1;

                pickerNext.disabled =
                    requestedPage >= pickerTotalPages;


                // ====================================
                // 6. AFFICHAGE DES QUESTIONS
                // ====================================

                for (const item of result.items) {

                    const row = document.createElement("li");

                    row.className = "akiba-game-picker-result";
                    row.dataset.type = item.type;


                    const textBlock =
                        document.createElement("div");

                    textBlock.className = "flex-grow-1";


                    const title =
                        document.createElement("div");

                    title.className = "fw-semibold";

                    title.textContent = item.question;


                    const details =
                        document.createElement("small");

                    details.className = "akiba-muted";

                    const kindLabel = item.type === "QCM"
                        ? "QCM"
                        : "QA";

                    details.textContent =
                        `${kindLabel} #${item.id} · ` +
                        item.categoryName;

                    textBlock.append(title, details);


                    const addButton =
                        document.createElement("button");

                    addButton.type = "button";

                    addButton.className =
                        "akiba-btn akiba-btn-secondary akiba-game-btn-sm";

                    addButton.textContent = "+ Ajouter";

                    addButton.dataset.type = item.type;

                    addButton.dataset.id = String(item.id);

                    addButton.dataset.label = item.question;


                    row.append(textBlock, addButton);

                    pickerResults.appendChild(row);
                }
            }

            catch (error) {

                if (
                    error.name === "AbortError" ||
                    !isCurrentRequest()
                ) {
                    return;
                }

                console.error(
                    "GameQuestionSearch",
                    error
                );

                clearPickerResults();

                pickerStatus.textContent =
                    "Erreur lors de la recherche : " +
                    error.message;
            }

            finally {

                if (pickerAbort === request) {

                    pickerAbort = null;
                }
            }
        }

        // ========================================
        // RECHERCHE TEXTUELLE TEMPORISEE
        // ========================================

        pickerText.addEventListener("input", () => {

            cancelPickerSearch();

            pickerPage = 1;

            clearPickerResults();

            pickerStatus.textContent = "Recherche...";

            searchTimer = setTimeout(() => {

                searchTimer = null;

                loadQuestionPage();

            }, 300);
        });


        // ========================================
        // FILTRES TYPE ET CATEGORIE
        // ========================================

        for (const element of [
            pickerKind,
            pickerCategory
        ]) {

            element.addEventListener("change", () => {

                pickerPage = 1;

                loadQuestionPage();
            });
        }


        // ========================================
        // FILTRE TAG AUTOCOMPLETE
        // ========================================

        pickerTagAutocomplete.addEventListener(
            "akiba:tag-selection-changed",

            event => {

                if (
                    event.detail?.fieldName !== "TagId" ||
                    !pickerDialog.open
                ) {
                    return;
                }

                pickerPage = 1;

                loadQuestionPage();
            }
        );


        pickerPrevious.addEventListener("click", () => {
            if (pickerPage > 1) {
                pickerPage--;
                loadQuestionPage();
            }
        });

        pickerNext.addEventListener("click", () => {
            if (pickerPage < pickerTotalPages) {
                pickerPage++;
                loadQuestionPage();
            }
        });

        // =====================================================
        // AJOUT À LA MANCHE CIBLE
        // =====================================================

        pickerResults.addEventListener("click", event => {
            if (!(event.target instanceof Element))
                return;

            const button = event.target.closest(
                "button[data-id][data-type]"
            );

            if (!button || !targetRound)
                return;

            const type = button.dataset.type;
            const id = Number(button.dataset.id);
            const label = button.dataset.label;

            if (
                !["QuestionAnswer", "QCM"].includes(type) ||
                !Number.isSafeInteger(id) ||
                id <= 0
            ) {
                showError("Référence de question invalide.");
                return;
            }

            const exists = getQuestions(targetRound).some(
                question =>
                    question.dataset.type === type &&
                    Number(question.dataset.questionId) === id
            );

            if (exists) {
                pickerStatus.textContent =
                    "Cette question est déjà présente " +
                    "dans cette manche.";
                return;
            }

            const newQuestion = questionTemplate.content
                .firstElementChild
                .cloneNode(true);

            newQuestion.dataset.entryId = "0";
            newQuestion.dataset.type = type;
            newQuestion.dataset.questionId = String(id);

            newQuestion.querySelector(".akiba-game-question-kind")
                .textContent = type === "QCM" ? "QCM" : "QA";

            newQuestion.querySelector(".question-label")
                .textContent = label;

            getQuestionList(targetRound)
                .appendChild(newQuestion);

            refresh();
            clearMessage();
            pickerDialog.close();
        });

        pickerDialog.addEventListener("close", () => {

            cancelPickerSearch();

            clearPickerResults();

            pickerTotalPages = 0;

            pickerStatus.textContent = "";

            targetRound = null;
        });

        container.addEventListener("click", event => {
            if (!(event.target instanceof Element))
                return;

            const button = event.target.closest(
                "button[data-action]"
            );

            if (!button || !container.contains(button))
                return;

            const action = button.dataset.action;

            const round = button.closest(".game-round");

            if (!round)
                return;

            const questionList = getQuestionList(round);

            // ---------------------------------------------
            // AJOUTER UNE QUESTION
            // ---------------------------------------------

            if (action === "open-picker") {
                openQuestionPicker(round);
                return;
            }

            // ---------------------------------------------
            // MONTER UNE MANCHE
            // ---------------------------------------------

            if (action === "up-round") {
                const previous = round.previousElementSibling;

                if (previous) {
                    container.insertBefore(round, previous);
                }
            }

            // ---------------------------------------------
            // DESCENDRE UNE MANCHE
            // ---------------------------------------------

            if (action === "down-round") {
                const next = round.nextElementSibling;

                if (next) {
                    container.insertBefore(next, round);
                }
            }

            // ---------------------------------------------
            // RETIRER UNE MANCHE VIDE
            // ---------------------------------------------

            if (action === "remove-round") {
                if (
                    getRounds().length <= 1 ||
                    getQuestions(round).length > 0
                ) {
                    return;
                }

                round.remove();
            }

            // ---------------------------------------------
            // ACTIONS SUR UNE QUESTION
            // ---------------------------------------------

            const question = button.closest(".game-question");

            if (question) {

                // Monter la question
                if (action === "up-question") {
                    const previous = question.previousElementSibling;

                    if (previous) {
                        questionList.insertBefore(
                            question,
                            previous
                        );
                    }
                }

                // Descendre la question
                if (action === "down-question") {
                    const next = question.nextElementSibling;

                    if (next) {
                        questionList.insertBefore(
                            next,
                            question
                        );
                    }
                }

                // Retirer la question
                if (action === "remove-question") {
                    question.remove();
                }
            }

            refresh();
            clearMessage();
        });

        // =====================================================
        // 9. VALIDATION AVANT ENREGISTREMENT
        // =====================================================

        // =====================================================
        // 10. ENREGISTREMENT DU GAME
        // =====================================================

        saveForm.addEventListener("submit", async event => {
            event.preventDefault();

            if (busy || saveButton.disabled)
                return;

            clearMessage();

            let request;

            try {
                // Construire et valider toute la composition
                request = buildGameRequest();

                const problems=arcadeIssues(request,settings());
                if(problems.length){showError(problems[0].message);await navigate(problems[0].section,problems[0].target);return;}
            }
            catch (error) {
                showError(error.message);
                return;
            }

            // ---------------------------------------------
            // IMPORTANT : renseigner Payload AVANT FormData
            // ---------------------------------------------

            const payload = JSON.stringify(request);

            payloadInput.value = payload;

            const formData = new FormData(saveForm);

            // Garantir la présence du JSON dans FormData
            formData.set("Payload", payload);

            const gameId = formData.get("Id");
            const revision = formData.get("Revision");

            // ---------------------------------------------
            // Contrôle de Revision pour une modification
            // ---------------------------------------------

            if (gameId && !revision) {
                showError(
                    "La révision du brouillon est absente. " +
                    "Recharge la page avant d'enregistrer."
                );
                return;
            }

            setBusy(true);
            saveButton.textContent = "Enregistrement...";

            try {
                // -----------------------------------------
                // Envoi POST MVC avec jeton antiforgery
                // -----------------------------------------

                const response = await fetch(saveForm.action, {
                    method: "POST",
                    body: formData,
                    credentials: "same-origin",
                    headers: {
                        "Accept": "application/json"
                    }
                });

                // -----------------------------------------
                // Lecture de la réponse
                // -----------------------------------------

                const contentType =
                    response.headers.get("content-type") ?? "";

                let result = null;

                if (contentType.includes("json")) {
                    result = await response.json();
                }

                // -----------------------------------------
                // Gestion des erreurs HTTP
                // -----------------------------------------

                if (!response.ok) {
                    let errorMessage =
                        result?.error ??
                        result?.title ??
                        `Erreur HTTP ${response.status}.`;

                    if (result?.errors) {
                        const details = Object.entries(result.errors)
                            .flatMap(([field, errors]) =>
                                errors.map(e => `${field} : ${e}`)
                            );

                        if (details.length > 0) {
                            errorMessage = details.join("\n");
                        }
                    }

                    console.error("SaveGame :", result);

                    showError(errorMessage);
                    return;
                }

                // -----------------------------------------
                // Vérification de la réponse du serveur
                // -----------------------------------------

                if (!result?.redirectUrl) {
                    showError(
                        "Le serveur n'a pas retourné l'URL du quiz enregistré."
                    );
                    return;
                }

                showSuccess("Quiz enregistré avec succès.");

                // -----------------------------------------
                // Recharger depuis SQLite
                // -----------------------------------------

                const redirect=savedRedirect(result.redirectUrl,active,location.href);
                allowLeave=true;
                window.location.assign(redirect);
            }
            catch (error) {
                console.error("SaveGame :", error);

                showError(
                    "Erreur de communication avec le serveur : " +
                    error.message
                );
            }
            finally {
                if(!allowLeave)setBusy(false);
                saveButton.textContent = "Enregistrer le quiz";
            }
        });

        // =====================================================
        // 11. INITIALISATION
        // =====================================================

        refresh();
        baseline=signature();
        updateStatus();
        navigate(normalizeSection(new URL(location.href).searchParams.get("section"),Boolean(root.dataset.id)));

    })();
}
