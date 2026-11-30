const params = new URLSearchParams(location.search);
const rawDomain = params.get('domain') || '';
const fullUrl = params.get('url') || '';
const hasPw = params.get('pw') === '1';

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

function submit(scope) {
  errText.textContent = '';
  chrome.runtime.sendMessage({
    type: 'add_whitelist',
    value: scope === 'WholeWebsite' ? wholeSiteDomain : fullUrl,
    scope,
    password: pwInput.value || ''
  }, (resp) => {
    if (resp && resp.ok) {
      location.replace(fullUrl || ('https://' + rawDomain));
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
