document.getElementById('goBackBtn')?.addEventListener('click', () => {
  if (chrome?.tabs?.getCurrent) {
    chrome.tabs.getCurrent((tab) => {
      if (tab?.id) {
        chrome.tabs.update(tab.id, { url: 'chrome://newtab' });
      }
    });
  } else {
    window.location.href = 'about:blank';
  }
});
