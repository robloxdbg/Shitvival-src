using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// The "Edit profile" button on a profile leads here: display name and bio.
[ApiController]
public class ProfileEditController(AppDb db) : ControllerBase
{
    [HttpGet("/users/profile/edit", Order = -1)]
    public async Task<IActionResult> Edit()
    {
        var me = HttpContext.CurrentUserOrNull();
        if (me is null) return Redirect("/login?ReturnUrl=%2Fusers%2Fprofile%2Fedit");
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == me.Id);
        var html = Page.Replace("__ID__", u.Id.ToString())
            .Replace("__NAME__", WebUtility.HtmlEncode(u.DisplayName))
            .Replace("__ABOUT__", WebUtility.HtmlEncode(u.About));
        Response.Headers.CacheControl = "no-store";
        return Content(html, "text/html; charset=utf-8");
    }

    const string Page = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Edit profile - Ryzon</title>
<style>
body { margin: 0; padding: 16px; background: #f2f4f5; color: #202227; font: 15px/1.4 Arial, Helvetica, sans-serif; }
main { max-width: 560px; margin: 16px auto; padding: 24px; background: #fff; border-radius: 8px; }
h1 { margin: 0 0 20px; font-size: 24px; }
label { display: block; margin: 16px 0 6px; font-weight: bold; }
input, textarea { box-sizing: border-box; width: 100%; padding: 9px; border: 1px solid #bdbebe; border-radius: 6px; font: inherit; }
textarea { min-height: 150px; resize: vertical; }
.row { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; margin-top: 20px; }
button { padding: 9px 22px; border: 0; border-radius: 6px; background: #335fff; color: #fff; font: inherit; cursor: pointer; }
button:disabled { opacity: .5; cursor: default; }
a { color: #202227; }
#msg.bad { color: #c0262b; }
</style>
</head>
<body>
<main>
<h1>Edit profile</h1>
<form id="form" data-id="__ID__">
<label for="name">Display name</label>
<input id="name" maxlength="20" value="__NAME__">
<label for="about">About</label>
<textarea id="about" maxlength="1000">
__ABOUT__</textarea>
<div class="row"><button id="save">Save</button><a href="/users/__ID__/profile">Back to profile</a><span id="msg" role="status"></span></div>
</form>
</main>
<script>
(function () {
  var form = document.getElementById('form'), name = document.getElementById('name'), about = document.getElementById('about');
  var msg = document.getElementById('msg'), save = document.getElementById('save'), token = '', savedName = name.value;
  async function send(method, url, body) {
    var go = function () {
      return fetch(url, { method: method, credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'x-csrf-token': token }, body: JSON.stringify(body) });
    };
    var res = await go();
    if (res.status === 403 && res.headers.get('x-csrf-token')) { token = res.headers.get('x-csrf-token'); res = await go(); }
    if (!res.ok) {
      var data = await res.json().catch(function () { return {}; });
      throw new Error((data.errors && data.errors[0] && data.errors[0].message) || data.title || 'Could not save.');
    }
  }
  form.addEventListener('submit', async function (e) {
    e.preventDefault();
    save.disabled = true; msg.className = ''; msg.textContent = 'Saving...';
    try {
      await send('POST', '/_h/users/v1/description', { description: about.value });
      if (name.value !== savedName) {
        await send('PATCH', '/_h/users/v1/users/' + form.dataset.id + '/display-names', { newDisplayName: name.value });
        savedName = name.value;
      }
      msg.textContent = 'Saved.';
    } catch (err) { msg.className = 'bad'; msg.textContent = err.message; }
    save.disabled = false;
  });
})();
</script>
</body>
</html>
""";
}
