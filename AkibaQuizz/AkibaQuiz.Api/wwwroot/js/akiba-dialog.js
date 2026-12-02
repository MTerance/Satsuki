const dialogId = "akiba-confirm-dialog";

let activeDialog = false;


export function confirmAction(options = {}) {

    const title =
        options.title ?? "Confirmation";

    const message =
        options.message
        ?? "Confirmer cette opération ?";

    const confirmLabel =
        options.confirmLabel ?? "Confirmer";

    const variant =
        options.variant === "danger"
            ? "danger"
            : "primary";


    // ======================================
    // RECUPERATION DU DIALOGUE
    // ======================================

    const dialog =
        document.getElementById(dialogId);

    const titleElement =
        document.getElementById(
            "akiba-confirm-title"
        );

    const messageElement =
        document.getElementById(
            "akiba-confirm-message"
        );

    const confirmButton =
        document.getElementById(
            "akiba-confirm-button"
        );


    // ======================================
    // FALLBACK NAVIGATEUR
    // ======================================

    if (!dialog ||
        typeof dialog.showModal !== "function" ||
        !titleElement ||
        !messageElement ||
        !confirmButton) {

        return Promise.resolve(
            window.confirm(message)
        );

    }

    if (activeDialog || dialog.open) {
        return Promise.resolve(false);
    }


    // ======================================
    // CONFIGURATION
    // ======================================

    titleElement.textContent = title;

    messageElement.textContent = message;

    confirmButton.textContent = confirmLabel;

    confirmButton.classList.remove(
        "akiba-btn-primary",
        "akiba-btn-danger"
    );

    confirmButton.classList.add(
        variant === "danger"
            ? "akiba-btn-danger"
            : "akiba-btn-primary"
    );

    dialog.dataset.variant = variant;

    // Réinitialiser la valeur pour éviter
    // de réutiliser une confirmation précédente.

    dialog.returnValue = "cancel";


    // ======================================
    // OUVERTURE ET RESULTAT
    // ======================================

    return new Promise((resolve, reject) => {

        activeDialog = true;

        function onClose() {

            activeDialog = false;

            resolve(
                dialog.returnValue === "confirm"
            );

        }

        dialog.addEventListener(
            "close",
            onClose,
            { once: true }
        );

        try {

            dialog.showModal();

        }
        catch (error) {

            dialog.removeEventListener(
                "close",
                onClose
            );

            activeDialog = false;

            reject(error);

        }

    });
}