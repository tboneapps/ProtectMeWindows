(() => {
  const STYLE_ID = 'protectme-safe-browsing-style';
  const IMG_VID_STYLE_ID = 'protectme-block-img-vid-style';
  const OVERLAY_ID = 'protectme-block-overlay';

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

  function setSafeBrowsingActive(active) {
    try { sessionStorage.setItem('pm_sb', active ? '1' : '0'); } catch {}
    const existing = document.getElementById(STYLE_ID);
    if (active) {
      if (!existing) {
        const style = document.createElement('style');
        style.id = STYLE_ID;
        style.textContent = `
          img, picture, video, canvas, svg[role="img"], [style*="background-image"], [role="listbox"] [style*="background"] {
            filter: brightness(0) !important;
            background-color: #000000 !important;
            background-image: none !important;
            pointer-events: none !important;
          }
          video { opacity: 1 !important; }
        `;
        (document.head || document.documentElement).appendChild(style);
      }
      document.querySelectorAll('video').forEach(v => {
        try { v.pause(); v.removeAttribute('src'); v.load(); } catch {}
      });
    } else if (existing) {
      existing.remove();
    }
  }

  function removeBlockOverlay() {
    const el = document.getElementById(OVERLAY_ID);
    if (el) el.remove();
  }

  function showBlockOverlay(domain, fullUrl, hasPassword) {
    if (document.getElementById(OVERLAY_ID)) return;
    const overlay = document.createElement('div');
    overlay.id = OVERLAY_ID;
    overlay.style.cssText = `
      position: fixed; inset: 0; z-index: 2147483647;
      background: #090909; color: #F3E7C4;
      display: flex; align-items: center; justify-content: center;
      font-family: 'Segoe UI', system-ui, sans-serif;
    `;
    overlay.innerHTML = `
      <div style="width:420px;max-width:92vw;background:#14120E;border:1.5px solid #D4AF37;border-radius:20px;padding:30px 26px;text-align:center;box-shadow:0 20px 60px rgba(0,0,0,0.85);">
        <div style="font-size:13px;letter-spacing:3px;color:#D4AF37;font-weight:800;margin-bottom:10px;">PROTECTME · SITE BLOCKED</div>
        <div style="font-size:20px;font-weight:700;color:#FFF8E7;margin-bottom:8px;word-break:break-word;">${domain}</div>
        <div style="font-size:13px;color:#A89F8D;margin-bottom:20px;">This website is not on your whitelist.</div>
        ${hasPassword ? `<input id="pm-pw" type="password" placeholder="Enter Master Password / PIN" style="width:100%;box-sizing:border-box;padding:11px 14px;border-radius:12px;border:1px solid #3A311E;background:#0A0A0A;color:#F3E7C4;font-size:14px;margin-bottom:14px;outline:none;"/>` : ''}
        <div id="pm-err" style="color:#F87171;font-size:12px;min-height:16px;margin-bottom:10px;"></div>
        <button id="pm-allow-site" style="width:100%;padding:12px;border:none;border-radius:14px;background:linear-gradient(90deg,#C59B27,#F3D98B,#C59B27);color:#0A0A0A;font-weight:800;font-size:14px;cursor:pointer;margin-bottom:10px;">Allow Whole Website (${domain})</button>
        <button id="pm-allow-page" style="width:100%;padding:11px;border:1px solid #D4AF37;border-radius:14px;background:transparent;color:#F3D98B;font-weight:700;font-size:13px;cursor:pointer;">Allow This Webpage Only</button>
      </div>
    `;
    (document.body || document.documentElement).appendChild(overlay);

    const submit = (scope) => {
      const pw = document.getElementById('pm-pw')?.value || '';
      const err = document.getElementById('pm-err');
      chrome.runtime.sendMessage({
        type: 'add_whitelist',
        value: scope === 'WholeWebsite' ? domain : fullUrl,
        scope,
        password: pw
      }, (resp) => {
        if (resp && resp.ok) {
          removeBlockOverlay();
          location.reload();
        } else if (err) {
          err.textContent = resp?.message || 'Incorrect password.';
        }
      });
    };

    document.getElementById('pm-allow-site')?.addEventListener('click', () => submit('WholeWebsite'));
    document.getElementById('pm-allow-page')?.addEventListener('click', () => submit('SpecificWebpage'));
  }

  function setBlockImageVideoTabs(active) {
    const existing = document.getElementById(IMG_VID_STYLE_ID);
    if (active) {
      if (!existing) {
        const style = document.createElement('style');
        style.id = IMG_VID_STYLE_ID;
        style.textContent = `
          a[href*="udm=2"], a[href*="udm=7"], a[href*="udm=39"], a[href*="tbm=isch"], a[href*="tbm=vid"],
          a[href*="/imghp"], a[href*="/videohp"], a[href*="/images/search"], a[href*="/videos/search"],
          a[href*="iax=images"], a[href*="iax=videos"], a[href*="ia=images"], a[href*="ia=videos"],
          a[href*="t=images"], a[href*="t=videos"], a[href*="cat=images"], a[href*="cat=videos"],
          a[href*="search.brave.com/images"], a[href*="search.brave.com/videos"],
          a[href*="images.search.yahoo.com"], a[href*="video.search.yahoo.com"],
          a[href*="bing.com/images"], a[href*="bing.com/videos"],
          a[href*="yandex.com/images"], a[href*="yandex.com/video"], a[href*="yandex.ru/images"], a[href*="yandex.ru/video"],
          a[href*="ecosia.org/images"], a[href*="ecosia.org/videos"],
          a[href*="image.baidu.com"], a[href*="v.baidu.com"],
          a[href*="/imagenes"], a[href*="/fotos"], a[href*="/bilder"], a[href*="/immagini"], a[href*="/afbeeldingen"], a[href*="/obrazy"],
          div[role="listitem"]:has(a[href*="udm=2"]), div[role="listitem"]:has(a[href*="udm=7"]), div[role="listitem"]:has(a[href*="udm=39"]),
          div[role="listitem"]:has(a[href*="tbm=isch"]), div[role="listitem"]:has(a[href*="tbm=vid"]),
          li:has(a[href*="/images/search"]), li:has(a[href*="/videos/search"]),
          li:has(a[href*="iax=images"]), li:has(a[href*="iax=videos"]) {
            display: none !important;
          }
        `;
        (document.head || document.documentElement).appendChild(style);
      }
      // Also hide JS-rendered Videos / Short videos / Images tabs on search engines across languages
      const host = (location.hostname || '').toLowerCase();
      if (/google\.|bing\.|duckduckgo\.|brave\.|yahoo\.|yandex\.|ecosia\.|qwant\.|startpage\.|baidu\./.test(host)) {
        const blockedTabLabels = new Set([
          'images', 'videos', 'short videos', 'video', 'image',
          'imágenes', 'imagenes', 'vídeos', 'videos cortos',
          'bilder', 'vidéos', 'immagini', 'afbeeldingen', 'obrazy', 'filmy',
          '画像', '動画', 'ショート動画', '이미지', '동영상', 'صور', 'فيديو'
        ]);
        document.querySelectorAll('a, [role="tab"], [role="listitem"], [role="menuitem"]').forEach(el => {
          const txt = (el.innerText || el.textContent || '').trim().toLowerCase();
          if (blockedTabLabels.has(txt)) {
            el.style.setProperty('display', 'none', 'important');
          }
        });
      }
    } else if (existing) {
      existing.remove();
    }
  }

  function applyStatus(status) {
    if (!status || !status.locked) {
      setSafeBrowsingActive(false);
      setBlockImageVideoTabs(false);
      removeBlockOverlay();
      return;
    }

    setBlockImageVideoTabs(!!status.blockImageVideo);

    const host = location.hostname || '';
    const url = location.href || '';
    const allowed = isWhitelisted(url, host, status.whitelist);

    if (allowed) {
      setSafeBrowsingActive(false);
      removeBlockOverlay();
      return;
    }

    if (status.safeBrowsing) {
      removeBlockOverlay();
      setSafeBrowsingActive(true);
    } else if (status.whitelistOnly) {
      setSafeBrowsingActive(false);
      showBlockOverlay(normalizeDomain(host), url, status.hasPassword);
    } else {
      setSafeBrowsingActive(false);
      removeBlockOverlay();
    }
  }

  function refresh() {
    try {
      chrome.runtime.sendMessage({ type: 'get_status' }, (status) => {
        if (!chrome.runtime.lastError && status) {
          applyStatus(status);
        } else {
          setSafeBrowsingActive(false);
        }
      });
    } catch {
      setSafeBrowsingActive(false);
    }
  }

  // Only pre-hide synchronously if this site was already in Safe Browsing mode —
  // so when Protection is OFF or on whitelisted sites (like tboneapps.com), images load at 100% full speed with zero delay!
  let wasSafeBrowsing = false;
  try { wasSafeBrowsing = sessionStorage.getItem('pm_sb') === '1'; } catch {}
  if (wasSafeBrowsing) setSafeBrowsingActive(true);
  refresh();
  setInterval(refresh, 1500);
})();
