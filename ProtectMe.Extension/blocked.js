const params = new URLSearchParams(location.search);
const domain = params.get('domain') || '';
const fullUrl = params.get('url') || '';
const hasPw = params.get('pw') === '1';

document.getElementById('domainText').textContent = domain;
document.getElementById('allowSiteBtn').textContent = `Allow Whole Website (${domain})`;
const pwInput = document.getElementById('pwInput');
const errText = document.getElementById('errText');
if (hasPw) pwInput.style.display = 'block';

function submit(scope) {
  errText.textContent = '';
  chrome.runtime.sendMessage({
    type: 'add_whitelist',
    value: scope === 'WholeWebsite' ? domain : fullUrl,
    scope,
    password: pwInput.value || ''
  }, (resp) => {
    if (resp && resp.ok) {
      location.replace(fullUrl || ('https://' + domain));
    } else {
      errText.textContent = resp?.message || 'Incorrect password.';
    }
  });
}

document.getElementById('allowSiteBtn').addEventListener('click', () => submit('WholeWebsite'));
document.getElementById('allowPageBtn').addEventListener('click', () => submit('SpecificWebpage'));

// Auto-return to the website if Protection is turned OFF!
setInterval(() => {
  chrome.runtime.sendMessage({ type: 'get_status' }, (status) => {
    if (!chrome.runtime.lastError && status && (!status.locked || !status.whitelistOnly)) {
      if (fullUrl) location.replace(fullUrl);
    }
  });
}, 1500);
