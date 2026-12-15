
/*
    AkibaQuizz - Categories Administration
    Version: 1.0.0
*/

function normalizeSearch(value) {

    return String(value ?? "")
        .normalize("NFD")
        .replace(/[\u0300-\u036f]/g, "")
        .toLocaleLowerCase("fr-FR")
        .trim();
}

function initializeCategorySearch(root) {

    const controls = root.querySelector(
        "#category-search-controls"
    );

    const input = root.querySelector(
        "#category-search"
    );

    const usageFilter = root.querySelector(
        "#category-usage-filter"
    );

    const resetButton = root.querySelector(
        "#category-search-reset"
    );

    const summary = root.querySelector(
        "#category-result-summary"
    );

    const emptyState = root.querySelector(
        "#category-search-empty"
    );

    const items = Array.from(
        root.querySelectorAll("[data-category-item]")
    );

    if (!input || !usageFilter || !items.length) {
        return;
    }

    const numberFormat =
        new Intl.NumberFormat("fr-FR");

    const searchIndex = items.map(item => ({

        element: item,

        used: item.dataset.categoryUsed === "true",

        text: normalizeSearch([
            item.dataset.categoryId,
            item.dataset.categoryName
        ].join(" "))
    }));

    function applyFilter() {

        const terms = normalizeSearch(input.value)
            .split(/\s+/)
            .filter(Boolean);

        let visibleCount = 0;

        for (const entry of searchIndex) {

            const matchesText = terms.every(
                term => entry.text.includes(term)
            );

            const matchesUsage =
                usageFilter.value === "all" ||
                (usageFilter.value === "used"
                    && entry.used) ||
                (usageFilter.value === "unused"
                    && !entry.used);

            const visible =
                matchesText && matchesUsage;

            entry.element.hidden = !visible;

            if (visible) {
                visibleCount++;
            }
        }

        if (summary) {
            summary.textContent =
                numberFormat.format(visibleCount) +
                " / " +
                numberFormat.format(items.length) +
                " catégories";
        }

        if (emptyState) {
            emptyState.hidden = visibleCount !== 0;
        }
    }

    function resetSearch() {

        input.value = "";
        usageFilter.value = "all";

        applyFilter();

        input.focus();
    }

    input.addEventListener("input", applyFilter);

    usageFilter.addEventListener(
        "change",
        applyFilter
    );

    resetButton?.addEventListener(
        "click",
        resetSearch
    );

    window.addEventListener(
        "pageshow",
        applyFilter
    );

    if (controls) {
        controls.hidden = false;
    }

    applyFilter();
}

function initializeCategoryDialog(root) {

    const dialog = root.querySelector(
        "#category-edit-dialog"
    );

    const idInput = root.querySelector(
        "#category-edit-id"
    );

    const nameInput = root.querySelector(
        "#category-edit-name"
    );

    const usage = root.querySelector(
        "#category-edit-usage"
    );

    const closeButton = root.querySelector(
        "#category-edit-close"
    );

    const cancelButton = root.querySelector(
        "#category-edit-cancel"
    );

    if (!dialog || !idInput || !nameInput || !usage) {
        return;
    }

    let opener = null;

    root.addEventListener("click", event => {

        if (!(event.target instanceof Element)) {
            return;
        }

        const button = event.target.closest(
            "[data-category-edit]"
        );

        if (!button || dialog.open) {
            return;
        }

        opener = button;

        idInput.value =
            button.dataset.id ?? "";

        nameInput.value =
            button.dataset.name ?? "";

        const count = Number(
            button.dataset.count ?? "0"
        );

        usage.textContent = count > 0
            ? `Cette catégorie est associée à ${count} question(s). Le renommage conserve les associations existantes.`
            : "Cette catégorie n'est actuellement associée à aucune question.";

        dialog.showModal();

        nameInput.focus();
        nameInput.select();
    });

    closeButton?.addEventListener(
        "click",
        () => dialog.close()
    );

    cancelButton?.addEventListener(
        "click",
        () => dialog.close()
    );

    dialog.addEventListener("close", () => {

        opener?.focus();

        opener = null;
    });
}

const root = document.getElementById(
    "akiba-categories"
);

if (root) {

    initializeCategorySearch(root);

    initializeCategoryDialog(root);
}
