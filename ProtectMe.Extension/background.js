let cachedStatus = {
  locked: false,
  safeBrowsing: false,
  whitelistOnly: false,
  blockPorn: false,
  blockImageVideo: false,
  hasPassword: false,
  whitelist: []
};

function normalizeDomain(raw) {
  let s = (raw || '').trim().toLowerCase();
  s = s.replace(/^https?:\/\//, '').replace(/^www\./, '');
  const slash = s.indexOf('/');
  if (slash >= 0) s = s.slice(0, slash);
  const colon = s.indexOf(':');
  if (colon >= 0) s = s.slice(0, colon);
  return s;
}

function normalizePageUrl(raw) {
  return (raw || '').trim().toLowerCase()
    .replace(/^https?:\/\//, '')
    .replace(/^www\./, '')
    .replace(/\/+$/, '');
}

function isSignInDomain(domain) {
  return domain === 'accounts.google.com' ||
         domain === 'appleid.apple.com' ||
         domain === 'idmsa.apple.com';
}

function isWhitelisted(url, host, list) {
  const normHost = normalizeDomain(host);
  if (isSignInDomain(normHost)) return true;
  if (!Array.isArray(list) || list.length === 0) return false;
  const normUrl = normalizePageUrl(url);
  for (const item of list) {
    if (!item || !item.value) continue;
    if (item.scope === 'WholeWebsite') {
      const d = normalizeDomain(item.value);
      if (d && (normHost === d || normHost.endsWith('.' + d))) return true;
    } else if (item.scope === 'SpecificWebpage') {
      const target = normalizePageUrl(item.value);
      if (target && normUrl === target) return true;
    }
  }
  return false;
}

let statusLoaded = false;

async function pollStatus() {
  try {
    const res = await fetch('http://127.0.0.1:8787/api/status', { cache: 'no-store' });
    if (res.ok) {
      cachedStatus = await res.json();
      statusLoaded = true;
    }
  } catch {
    cachedStatus = { locked: false, safeBrowsing: false, whitelistOnly: false, blockPorn: false, blockImageVideo: false, hasPassword: false, whitelist: [] };
  }
}

function isAdultUrl(domain, url) {
  if (!domain || domain === 'jw.org' || domain.endsWith('.jw.org')) return false;
  const adultTokens = [
    'porn', 'xxx', 'xvideos', 'xnxx', 'xhamster', 'redtube', 'youporn', 'tube8',
    'spankbang', 'brazzers', 'onlyfans', 'chaturbate', 'stripchat', 'bongacams',
    'cam4', 'livejasmin', 'myfreecams', 'hentai', 'rule34', 'nhentai', 'hanime',
    'fapello', 'erome', 'eporner', 'tnaflix', 'motherless', 'beeg', 'txxx',
    'hclips', 'upornia', 'drtuber', 'sex.com', 'nsfw', 'adultfriendfinder'
  ];
  const d = domain.toLowerCase();
  const u = (url || '').toLowerCase();
  return adultTokens.some(t => d.includes(t) || (u.includes('q=') && u.includes(t)));
}

function checkAndRedirectTab(tabId, url) {
  if (!url || (!url.startsWith('http://') && !url.startsWith('https://'))) return;
  if (!cachedStatus.locked) return;
  try {
    const parsed = new URL(url);
    const domain = normalizeDomain(parsed.hostname);
    if (!domain || domain === '127.0.0.1' || domain === 'localhost') return;

    // Pornography Blocker ALWAYS takes priority — never offer whitelist buttons!
    if (cachedStatus.blockPorn && isAdultUrl(domain, url)) {
      chrome.tabs.update(tabId, { url: chrome.runtime.getURL('protected.html') });
      return;
    }

    if (!cachedStatus.whitelistOnly || cachedStatus.safeBrowsing) return;
    if (isWhitelisted(url, parsed.hostname, cachedStatus.whitelist)) return;

    const blockedPage = chrome.runtime.getURL('blocked.html') +
      '?domain=' + encodeURIComponent(domain) +
      '&url=' + encodeURIComponent(url) +
      '&pw=' + (cachedStatus.hasPassword ? '1' : '0');
    chrome.tabs.update(tabId, { url: blockedPage });
  } catch {}
}

chrome.tabs.onUpdated.addListener(async (tabId, changeInfo, tab) => {
  const url = changeInfo.url || tab?.url;
  if (!url) return;
  if (!statusLoaded) await pollStatus();
  checkAndRedirectTab(tabId, url);
});

pollStatus();
setInterval(pollStatus, 1500);

chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (msg?.type === 'get_status') {
    if (statusLoaded) {
      sendResponse(cachedStatus);
      return false;
    }
    pollStatus().then(() => sendResponse(cachedStatus));
    return true;
  }
  if (msg?.type === 'add_whitelist') {
    fetch('http://127.0.0.1:8787/api/whitelist', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        value: msg.value,
        scope: msg.scope,
        password: msg.password || ''
      })
    })
      .then(r => r.json())
      .then(async data => {
        await pollStatus();
        sendResponse(data);
      })
      .catch(() => sendResponse({ ok: false, message: 'Could not reach ProtectMe service.' }));
    return true;
  }
});
