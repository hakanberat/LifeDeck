(function () {
    "use strict";

    function getItem(key) {
        return localStorage.getItem(key);
    }

    function compareAndSet(key, expectedValue, newValue) {
        try {
            if (localStorage.getItem(key) !== expectedValue) {
                return "conflict";
            }

            localStorage.setItem(key, newValue);
            return "saved";
        } catch (error) {
            if (error && (
                error.name === "QuotaExceededError" ||
                error.name === "NS_ERROR_DOM_QUOTA_REACHED")) {
                return "quota";
            }

            return "unavailable";
        }
    }

    window.LifeDeckStorage = Object.freeze({
        getItem,
        compareAndSet
    });
})();
