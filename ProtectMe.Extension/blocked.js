const params = new URLSearchParams(location.search);
const rawDomain = params.get('domain') || '';
const fullUrl = params.get('url') || '';
let hasPw = params.get('pw') === '1';

function getRootDomain(host) {
  const parts = (host || '').toLowerCase().split('.').filter(Boolean);
  if (parts.length <= 2) return parts.join('.');
  const twoPartTlds = new Set(['co.uk', 'org.uk', 'ac.uk', 'gov.uk', 'com.au', 'co.nz', 'co.jp', 'com.br', 'co.za']);
  const lastTwo = parts.slice(-2).join('.');
  if (twoPartTlds.has(lastTwo) && parts.length >= 3) {
    return parts.slice(-3).join('.');
  }
  return lastTwo;
}

const wholeSiteDomain = getRootDomain(rawDomain);

document.getElementById('domainText').textContent = rawDomain;
document.getElementById('allowSiteBtn').textContent = `Allow Whole Website (${wholeSiteDomain})`;
const pwInput = document.getElementById('pwInput');
const errText = document.getElementById('errText');
if (hasPw) pwInput.style.display = 'block';

function syncStatus() {
  chrome.runtime.sendMessage({ type: 'get_status' }, (status) => {
    if (chrome.runtime.lastError || !status) return;
    if (!status.locked || !status.whitelistOnly) {
      if (fullUrl) location.replace(fullUrl);
      return;
    }
    if (status.hasPassword) {
      hasPw = true;
      pwInput.style.display = 'block';
    }
  });
}

syncStatus();
setInterval(syncStatus, 1500);

function submit(scope) {
  errText.textContent = '';
  if (hasPw && !pwInput.value.trim()) {
    pwInput.style.display = 'block';
    pwInput.focus();
    errText.textContent = 'Enter your Master Password or PIN first.';
    return;
  }

  chrome.runtime.sendMessage({
    type: 'add_whitelist',
    value: scope === 'WholeWebsite' ? wholeSiteDomain : fullUrl,
    scope,
    password: pwInput.value || ''
  }, (resp) => {
    if (resp && resp.ok) {
      location.replace(fullUrl || ('https://' + rawDomain));
    } else {
      // If a password was set after this page opened, reveal the password input cleanly
      if (pwInput.style.display === 'none') {
        hasPw = true;
        pwInput.style.display = 'block';
        pwInput.focus();
        errText.textContent = 'Enter your Master Password or PIN to allow this site.';
      } else {
        errText.textContent = resp?.error || resp?.message || 'Incorrect password.';
      }
    }
  });
}

document.getElementById('allowSiteBtn').addEventListener('click', () => submit('WholeWebsite'));
document.getElementById('allowPageBtn').addEventListener('click', () => submit('SpecificWebpage'));
