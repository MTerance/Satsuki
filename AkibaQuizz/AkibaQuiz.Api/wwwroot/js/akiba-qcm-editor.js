/*
    AkibaQuizz - QCM Editor
    Version: 1.0.0
*/

const root = document.getElementById(
    "akiba-qcm-editor"
);

const form = document.getElementById(
    "akiba-qcm-editor-form"
);

if (root && form) {
    initializeQcmEditor(root, form);
}


function initializeQcmEditor(root, form) {

    const MIN_ANSWERS = 2;
    const MAX_ANSWERS = 8;

    const rows = Array.from(
        root.querySelectorAll("[data-qcm-row]")
    );

    const addButton = root.querySelector(
        "#addAnswer"
    );

    const visibleCounter = root.querySelector(
        "#qcmVisibleCount"
    );

    const filledCounter = root.querySelector(
        "#qcmFilledCount"
    );

    const correctCounter = root.querySelector(
        "#qcmCorrectCount"
    );

    const validationPanel = root.querySelector(
        "#qcmValidation"
    );

    let submissionAttempted = false;


    // ======================================
    // ACCES AUX CHAMPS
    // ======================================

    function getTextInput(row) {

        return row.querySelector(
            'input[type="text"]'
        );
    }

    function getCheckbox(row) {

        return row.querySelector(
            'input[type="checkbox"]'
        );
    }

    function getVisibleRows() {

        return rows.filter(row => !row.hidden);
    }

    function isFilled(row) {

        return Boolean(
            getTextInput(row)?.value.trim()
        );
    }

    function isCorrect(row) {

        return getCheckbox(row)?.checked === true;
    }


    // ======================================
    // INITIALISATION DES LIGNES
    // ======================================

    rows.forEach((row, index) => {

        const visible =
            index < MIN_ANSWERS ||
            isFilled(row) ||
            isCorrect(row);

        row.hidden = !visible;

    });


    // ======================================
    // ETAT DES PROPOSITIONS
    // ======================================

    function getState() {

        const visibleRows = getVisibleRows();

        const filledRows = rows.filter(isFilled);

        const correctRows = filledRows.filter(
            isCorrect
        );

        const emptyCorrectRows = rows.filter(
            row => isCorrect(row) && !isFilled(row)
        );

        const errors = [];

        if (filledRows.length < MIN_ANSWERS) {

            errors.push(
                "Au moins deux propositions " +
                "doivent être renseignées."
            );
        }

        if (filledRows.length > MAX_ANSWERS) {

            errors.push(
                "Un QCM ne peut pas contenir " +
                "plus de huit propositions."
            );
        }

        if (correctRows.length === 0) {

            errors.push(
                "Au moins une réponse correcte " +
                "doit être sélectionnée."
            );
        }

        if (emptyCorrectRows.length > 0) {

            errors.push(
                "Une proposition vide ne peut " +
                "pas être correcte."
            );
        }

        return {

            visibleRows,
            filledRows,
            correctRows,
            emptyCorrectRows,
            errors,

            valid: errors.length === 0
        };
    }


    // ======================================
    // ACTUALISATION DES INDICATEURS
    // ======================================

    function updateCounters(state) {

        if (visibleCounter) {

            visibleCounter.textContent =
                String(state.visibleRows.length);
        }

        if (filledCounter) {

            filledCounter.textContent =
                String(state.filledRows.length);
        }

        if (correctCounter) {

            correctCounter.textContent =
                String(state.correctRows.length);
        }
    }


    // ======================================
    // ACTUALISATION DES COULEURS
    // ======================================

    function updateRows() {

        rows.forEach(row => {

            const filled = isFilled(row);
            const correct = isCorrect(row);

            row.dataset.correct =
                String(filled && correct);

            row.dataset.invalid =
                String(!filled && correct);

            const label = row.querySelector(
                "[data-qcm-correct-label]"
            );

            if (label) {

                label.textContent = correct
                    ? "Réponse correcte"
                    : "Marquer comme correcte";
            }
        });
    }


    // ======================================
    // ETAT DU BOUTON AJOUTER
    // ======================================

    function updateAddButton(state) {

        if (!addButton) {
            return;
        }

        const available = rows.some(
            row => row.hidden
        );

        addButton.disabled =
            !available ||
            state.visibleRows.length >= MAX_ANSWERS;
    }


    // ======================================
    // VALIDATION VISUELLE
    // ======================================

    function updateValidation(state) {

        if (!validationPanel) {
            return;
        }

        validationPanel.replaceChildren();

        if (state.valid) {

            validationPanel.dataset.state = "valid";

            validationPanel.textContent =
                "Configuration des propositions valide.";

            return;
        }

        if (!submissionAttempted) {

            validationPanel.dataset.state =
                "pending";

            validationPanel.textContent =
                "Renseigner entre 2 et 8 propositions " +
                "et sélectionner au moins une " +
                "réponse correcte.";

            return;
        }

        validationPanel.dataset.state = "invalid";

        const list = document.createElement("ul");

        state.errors.forEach(error => {

            const item = document.createElement("li");

            item.textContent = error;

            list.appendChild(item);
        });

        validationPanel.appendChild(list);
    }


    // ======================================
    // ACTUALISATION GENERALE
    // ======================================

    function refresh() {

        const state = getState();

        updateCounters(state);

        updateRows();

        updateAddButton(state);

        updateValidation(state);

        return state;
    }


    // ======================================
    // AJOUT D'UNE PROPOSITION
    // ======================================

    addButton?.addEventListener("click", () => {

        if (getVisibleRows().length >= MAX_ANSWERS) {
            return;
        }

        const row = rows.find(
            candidate => candidate.hidden
        );

        if (!row) {
            return;
        }

        row.hidden = false;

        refresh();

        getTextInput(row)?.focus();
    });


    // ======================================
    // RETRAIT D'UNE PROPOSITION
    // ======================================

    rows.forEach((row, index) => {

        const removeButton = row.querySelector(
            ".remove-answer"
        );

        removeButton?.addEventListener(
            "click",
            () => {

                // Les deux premières lignes
                // restent toujours disponibles.

                if (index < MIN_ANSWERS) {
                    return;
                }

                const input = getTextInput(row);
                const checkbox = getCheckbox(row);

                if (input) {
                    input.value = "";
                }

                if (checkbox) {
                    checkbox.checked = false;
                }

                row.hidden = true;

                refresh();

                addButton?.focus();
            }
        );
    });


    // ======================================
    // EVENEMENTS DE SAISIE
    // ======================================

    root.addEventListener("input", event => {

        if (event.target.closest("[data-qcm-row]")) {
            refresh();
        }
    });

    root.addEventListener("change", event => {

        if (event.target.closest("[data-qcm-row]")) {
            refresh();
        }
    });


    // ======================================
    // VALIDATION AVANT SOUMISSION
    // ======================================

    form.addEventListener("submit", event => {

        submissionAttempted = true;

        const state = refresh();

        if (state.valid) {
            return;
        }

        event.preventDefault();

        if (state.emptyCorrectRows.length > 0) {

            getTextInput(
                state.emptyCorrectRows[0]
            )?.focus();

            return;
        }

        if (state.filledRows.length < MIN_ANSWERS) {

            const emptyRow =
                state.visibleRows.find(
                    row => !isFilled(row)
                );

            if (emptyRow) {
                getTextInput(emptyRow)?.focus();
                return;
            }
        }

        if (state.correctRows.length === 0) {

            const firstFilled = state.filledRows[0];

            if (firstFilled) {
                getCheckbox(firstFilled)?.focus();
                return;
            }
        }

        validationPanel?.focus();
    });


    // ======================================
    // RESTAURATION DU NAVIGATEUR
    // ======================================

    window.addEventListener("pageshow", () => {
        refresh();
    });


    // ======================================
    // PREMIER RENDU
    // ======================================

    refresh();
}