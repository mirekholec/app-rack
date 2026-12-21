// Keeps the page the user came from (returnUrl) and shows the error after a failed sign-in.
(function() {
  "use strict";

  var query = new URLSearchParams(window.location.search);
  var returnUrl = query.get("returnUrl");
  if (returnUrl) {
    document.getElementById("returnUrl").value = returnUrl;
  }

  document.getElementById("error").hidden = query.get("error") !== "1";
})();
