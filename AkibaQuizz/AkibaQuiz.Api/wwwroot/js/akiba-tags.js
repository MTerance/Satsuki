/*
    AkibaQuizz - Tags Administration
    Version: 1.2.0
*/


/* =========================================
   VALIDATION DES COULEURS
   ========================================= */

const HEX_COLOR_PATTERN = /^#[0-9a-fA-F]{6}$/;

function isValidColor(value) {

    return HEX_COLOR_PATTERN.test(value);
}


/* =========================================
   INITIALISATION DES EDITEURS
   ========================================= */

function initializeTagEditors(root) {

    const editors = root.querySelectorAll(
        "[data-tag-editor]"
    );

    editors.forEach(initializeTagEditor);
}


function initializeTagEditor(editor) {

    const nameInput = editor.querySelector(
        "[data-tag-name-input]"
    );

    const colorInput = editor.querySelector(
        "[data-tag-color-input]"
    );

    const picker = editor.querySelector(
        "[data-tag-color-picker]"
    );

    const pickerControls = editor.querySelector(
        "[data-tag-picker-controls]"
    );

    const clearButton = editor.querySelector(
        "[data-tag-clear-color]"
    );

    const preview = editor.querySelector(
        "[data-tag-preview]"
    );

    const previewName = editor.querySelector(
        "[data-tag-preview-name]"
    );

    const swatch = editor.querySelector(
        "[data-tag-swatch]"
    );

    const colorStatus = editor.querySelector(
        "[data-tag-color-status]"
    );

    if (!nameInput || !colorInput) {
        return;
    }


    /* =====================================
       ACTUALISATION DE L'APERCU
       ===================================== */

    function refreshPreview() {

        const name = nameInput.value.trim();

        const color = colorInput.value;

        const hasColor = color.length > 0;

        const valid = isValidColor(color);

        const invalid = hasColor && !valid;

        if (previewName) {

            previewName.textContent =
                name || "Nouveau tag";
        }

        if (valid) {

            if (picker) {
                picker.value = color.toLowerCase();
            }

            if (swatch) {
                swatch.style.backgroundColor = color;
            }

            if (preview) {
                preview.style.borderColor = color;
            }
        }
        else {

            if (picker) {
                picker.value = "#718096";
            }

            if (swatch) {
                swatch.style.backgroundColor = "";
            }

            if (preview) {
                preview.style.borderColor = "";
            }
        }

        colorInput.setAttribute(
            "aria-invalid",
            String(invalid)
        );

        if (colorStatus) {

            colorStatus.dataset.invalid =
                String(invalid);

            if (!hasColor) {

                colorStatus.textContent =
                    "Aucune couleur personnalisée.";
            }
            else if (valid) {

                colorStatus.textContent =
                    "Couleur : " + color.toUpperCase();
            }
            else {

                colorStatus.textContent =
                    "Format attendu : #RRGGBB.";
            }
        }
    }


    /* =====================================
       EVENEMENTS
       ===================================== */

    nameInput.addEventListener(
        "input",
        refreshPreview
    );

    colorInput.addEventListener(
        "input",
        refreshPreview
    );

    function synchronizePicker() {

        if (!picker) {
            return;
        }

        colorInput.value = picker.value.toUpperCase();

        refreshPreview();
    }

    picker?.addEventListener(
        "input",
        synchronizePicker
    );

    picker?.addEventListener(
        "change",
        synchronizePicker
    );

    clearButton?.addEventListener("click", () => {

        colorInput.value = "";

        refreshPreview();

        colorInput.focus();
    });


    /* =====================================
       INITIALISATION
       ===================================== */

    if (pickerControls) {
        pickerControls.hidden = false;
    }

    refreshPreview();

    window.addEventListener(
        "pageshow",
        refreshPreview
    );
}


/* =========================================
   NORMALISATION DE LA RECHERCHE
   ========================================= */

function normalizeSearch(value) {

    return String(value ?? "")
        .normalize("NFD")
        .replace(/[\u0300-\u036f]/g, "")
        .toLocaleLowerCase("fr-FR")
        .trim();
}


/* =========================================
   RECHERCHE LOCALE DES TAGS
   ========================================= */

function initializeTagSearch(root) {

    const searchControls = root.querySelector(
        "#akiba-tag-search-controls"
    );

    const searchInput = root.querySelector(
        "#akiba-tag-search"
    );

    const usageFilter = root.querySelector(
        "#akiba-tag-usage-filter"
    );

    const resetButton = root.querySelector(
        "#akiba-tag-search-reset"
    );

    const emptyResetButton = root.querySelector(
        "#akiba-tag-empty-reset"
    );

    const visibleCounter = root.querySelector(
        "#akiba-tag-visible-count"
    );

    const summary = root.querySelector(
        "#akiba-tag-result-summary"
    );

    const emptyState = root.querySelector(
        "#akiba-tag-search-empty"
    );

    const items = Array.from(
        root.querySelectorAll("[data-tag-item]")
    );

    if (!searchInput || !items.length) {
        return;
    }


    const searchIndex = items.map(item => ({

        element: item,

        used: item.dataset.tagUsed === "true",

        text: normalizeSearch([
            item.dataset.tagId,
            item.dataset.tagName,
            item.dataset.tagColor
        ].join(" "))

    }));

    const numberFormat =
        new Intl.NumberFormat("fr-FR");


    /* =====================================
       FILTRAGE
       ===================================== */
    function applyFilter() {

        const query = normalizeSearch(
            searchInput.value
        );

        const terms = query
            .split(/\s+/)
            .filter(Boolean);

        const selectedUsage =
            usageFilter?.value ?? "all";

        let visibleCount = 0;

        searchIndex.forEach(entry => {

            const matchesText = terms.every(
                term => entry.text.includes(term)
            );

            const matchesUsage =
                selectedUsage === "all" ||
                (selectedUsage === "used"
                    && entry.used) ||
                (selectedUsage === "unused"
                    && !entry.used);

            const matches =
                matchesText && matchesUsage;

            entry.element.hidden = !matches;

            if (matches) {
                visibleCount++;
            }
        });

        if (visibleCounter) {

            visibleCounter.textContent =
                numberFormat.format(visibleCount);
        }

        if (summary) {

            summary.textContent =
                numberFormat.format(visibleCount) +
                " / " +
                numberFormat.format(items.length) +
                " tags";
        }

        if (emptyState) {

            emptyState.hidden =
                visibleCount !== 0;
        }
    }

    /* =====================================
       REINITIALISATION
       ===================================== */

    function resetSearch() {

        searchInput.value = "";

        if (usageFilter) {
            usageFilter.value = "all";
        }

        applyFilter();

        searchInput.focus();
    }


    /* =====================================
       EVENEMENTS
       ===================================== */

    searchInput.addEventListener(
        "input",
        applyFilter
    );

    usageFilter?.addEventListener(
        "change",
        applyFilter
    );

    resetButton?.addEventListener(
        "click",
        resetSearch
    );

    emptyResetButton?.addEventListener(
        "click",
        resetSearch
    );

    if (searchControls) {
        searchControls.hidden = false;
    }

    window.addEventListener(
        "pageshow",
        applyFilter
    );

    applyFilter();
}

/* =========================================
   DIALOGUE UNIQUE DE MODIFICATION
   ========================================= */
function initializeTagDialog(root) {
    const dialog = root.querySelector("#tag-edit-dialog");
    const idInput = root.querySelector("#tag-edit-id");
    const nameInput = root.querySelector("#tag-edit-name");
    const colorInput = root.querySelector("#tag-edit-color");
    const qaCount = root.querySelector("#tag-edit-qa");
    const qcmCount = root.querySelector("#tag-edit-qcm");
    const usage = root.querySelector("#tag-edit-usage");
    const closeButton = root.querySelector("#tag-edit-close");
    const cancelButton = root.querySelector("#tag-edit-cancel");
    if (!dialog || !idInput || !nameInput || !colorInput || !qaCount || !qcmCount || !usage) {
        return;
    }
    const numberFormat = new Intl.NumberFormat("fr-FR");
    let opener = null;
    root.addEventListener("click", event => {
        if (!(event.target instanceof Element)) return;
        const button = event.target.closest("[data-tag-edit]");
        if (!button || dialog.open) return;
        opener = button;
        idInput.value = button.dataset.id ?? "";
        nameInput.value = button.dataset.name ?? "";
        colorInput.value = button.dataset.color ?? "";
        const qa = Number(button.dataset.qa ?? "0");
        const qcm = Number(button.dataset.qcm ?? "0");
        const associations = Number(button.dataset.associations ?? "0");
        qaCount.textContent = numberFormat.format(qa);
        qcmCount.textContent = numberFormat.format(qcm);
        const total = qa + qcm;
        if (associations > 0) {
            usage.textContent = `Questions associées : ${numberFormat.format(total)}. ` +
                "La modification du tag conserve les associations existantes.";
        } else {
            usage.textContent = "Ce tag n'est actuellement associé à aucune question.";
        }
        nameInput.dispatchEvent(new Event("input", { bubbles: true }));
        dialog.showModal();
        nameInput.focus();
        nameInput.select();
    });
    closeButton?.addEventListener("click", () => dialog.close());
    cancelButton?.addEventListener("click", () => dialog.close());
    dialog.addEventListener("close", () => {
        opener?.focus();
        opener = null;
    });
}

const root = document.getElementById("akiba-tags");

if (root) {
    initializeTagEditors(root);
    initializeTagSearch(root);
    initializeTagDialog(root);
}
