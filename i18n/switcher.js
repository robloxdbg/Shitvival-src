(function () {
  var LOCALES = [
    ["en-us", "English"], ["de-de", "Deutsch"], ["es-es", "Español"], ["fr-fr", "Français"],
    ["it-it", "Italiano"], ["pt-br", "Português"], ["ja-jp", "日本語"], ["ko-kr", "한국어"],
    ["zh-cn", "简体中文"], ["zh-tw", "繁體中文"], ["ru-ru", "Русский"], ["pl-pl", "Polski"],
    ["tr-tr", "Türkçe"], ["vi-vn", "Tiếng Việt"], ["th-th", "ไทย"], ["id-id", "Bahasa Indonesia"],
    ["nl-nl", "Nederlands"], ["sv-se", "Svenska"]
  ];

  function current() {
    var m = document.cookie.match(/(?:^|;\s*)RobloxLocale=([^;]+)/);
    return m ? decodeURIComponent(m[1]) : "en-us";
  }

  function wire(sel) {
    if (sel.__wired) return;
    sel.__wired = 1;
    sel.addEventListener("change", function () {
      fetch("/v1/locales/set-user-supported-locale", {
        method: "POST", headers: { "Content-Type": "application/json" }, credentials: "include",
        body: JSON.stringify({ supportedLocaleCode: sel.value.replace(/-/g, "_") })
      }).then(function () { location.reload(); });
    });
  }

  function fill() {
    var sel = document.getElementById("language-switcher");
    if (!sel) return false;
    if (sel.options.length >= LOCALES.length) { wire(sel); return true; }
    var cur = current();
    sel.textContent = "";
    LOCALES.forEach(function (l) {
      var o = document.createElement("option");
      o.value = l[0];
      o.textContent = l[1];
      if (l[0] === cur) o.selected = true;
      sel.appendChild(o);
    });
    sel.value = cur;
    wire(sel);
    return true;
  }

  var ticks = 0;
  var timer = setInterval(function () {
    fill();
    if (++ticks > 120) clearInterval(timer);
  }, 500);

  setTimeout(function () {
    var all = [].map.call(document.querySelectorAll("select"), function (s) {
      return { id: s.id, cls: (s.className || "").slice(0, 40), opts: s.options.length,
               first: s.options[0] ? s.options[0].text : null };
    });
    var sw = document.getElementById("language-switcher");
    var eng = null;
    var all2 = document.querySelectorAll("body *");
    for (var i = 0; i < all2.length; i++) {
      var el = all2[i];
      if (el.children.length === 0 && (el.textContent || "").trim() === "English") { eng = el; break; }
    }
    var payload = {
      englishNode: eng ? { tag: eng.tagName, cls: (eng.className || "").slice(0, 60), id: eng.id,
                           parentTag: eng.parentElement ? eng.parentElement.tagName : null,
                           parentCls: eng.parentElement ? (eng.parentElement.className || "").slice(0, 60) : null } : null,
      comboboxes: document.querySelectorAll('[role="combobox"],[aria-haspopup="listbox"]').length,
      url: location.pathname,
      cookie: current(),
      lang: document.documentElement.lang,
      switcherOpts: sw ? sw.options.length : -1,
      selectCount: all.length,
      selects: all.slice(0, 6),
      langDynamic: typeof window.Roblox !== "undefined" && !!window.Roblox.LangDynamic
    };
    fetch("/v1/locales/debug", {
      method: "POST", headers: { "Content-Type": "application/json" },
      credentials: "include", body: JSON.stringify(payload)
    }).catch(function () {});
  }, 8000);
})();
