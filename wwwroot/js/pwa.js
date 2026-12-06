(function () {
    "use strict";

    if (!("serviceWorker" in navigator)) {
        return;
    }

    let refreshing = false;
    let registration;
    let hadController = Boolean(navigator.serviceWorker.controller);

    function showUpdate(reg) {
        registration = reg;

        let banner = document.getElementById("lifedeck-update");
        if (banner) {
            banner.hidden = false;
            return;
        }

        banner = document.createElement("div");
        banner.id = "lifedeck-update";
        banner.className = "lifedeck-update";
        banner.setAttribute("role", "status");

        const message = document.createElement("span");
        message.textContent = "A LifeDeck update is ready.";

        const button = document.createElement("button");
        button.type = "button";
        button.textContent = "Update now";
        button.addEventListener("click", () => {
            button.disabled = true;
            registration.waiting?.postMessage({ type: "SKIP_WAITING" });
        });

        banner.append(message, button);
        document.body.appendChild(banner);
    }

    navigator.serviceWorker.addEventListener("controllerchange", () => {
        if (!hadController) {
            hadController = true;
            return;
        }

        if (refreshing) {
            return;
        }

        refreshing = true;
        location.reload();
    });

    navigator.serviceWorker.register(
        "service-worker.js",
        { updateViaCache: "none" }
    ).then(reg => {
        registration = reg;

        if (reg.waiting) {
            showUpdate(reg);
        }

        reg.addEventListener("updatefound", () => {
            const worker = reg.installing;
            worker?.addEventListener("statechange", () => {
                if (worker.state === "installed" &&
                    navigator.serviceWorker.controller) {
                    showUpdate(reg);
                }
            });
        });

        window.setInterval(() => {
            reg.update().catch(() => {
                // Offline update checks are expected and non-fatal.
            });
        }, 60 * 60 * 1000);
    }).catch(() => {
        // The application remains usable online when registration is blocked.
    });

    window.LifeDeckPwa = Object.freeze({
        checkForUpdate: () => registration?.update()
    });
})();
