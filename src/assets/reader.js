// Режим читання: лише текст і картинки статті. Працює всередині самої сторінки, нічого нікуди не надсилає.
(set => {
  const id = 'lumen-reader', root = document.documentElement, old = document.getElementById(id);
  if (old) { old.remove(); root.style.overflow = window.__lumenOver || ''; return 'off'; }
  let a;
  try { a = new Readability(document.cloneNode(true), { serializer: e => e, charThreshold: 200 }).parse(); } catch (e) { return 'none'; }
  if (!a || !a.content || (a.textContent || '').trim().length < 200) return 'none';
  const host = document.createElement('div'); host.id = id;
  host.style.cssText = 'all:initial;position:fixed;inset:0;z-index:2147483647;overflow:auto;overscroll-behavior:contain;outline:0'; host.tabIndex = -1;
  const sh = host.attachShadow({ mode: 'open' }), css = new CSSStyleSheet();
  css.replaceSync(`
    :host{--size:19px;--bg:#0e1632;--fg:#dfe7ff;--soft:#a9b7e6;--link:#7fb2ff;--line:#2a3a77;background:var(--bg)!important}
    article{max-width:42em;margin:0 auto;padding:56px 28px 120px;font:400 var(--size)/1.65 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;color:var(--fg);overflow-wrap:break-word}
    header{margin-bottom:1.6em;padding-bottom:1.2em;border-bottom:1px solid var(--line)}
    header h1{font-size:1.75em;line-height:1.2;margin:0 0 .5em;font-weight:650;text-wrap:balance} header p{margin:0;color:var(--soft);font-size:.82em}
    h1,h2,h3,h4{line-height:1.28;margin:1.6em 0 .5em;font-weight:650} h2{font-size:1.35em} h3{font-size:1.15em}
    p,ul,ol,blockquote,pre,figure,table{margin:0 0 1.1em} a{color:var(--link)} img,video,svg{max-width:100%!important;height:auto!important;border-radius:10px}
    figure{margin-inline:0} figcaption{color:var(--soft);font-size:.82em;margin-top:.5em} blockquote{margin-left:0;padding-left:1.1em;border-left:3px solid var(--line);color:var(--soft)}
    pre,code{font-family:Consolas,monospace;font-size:.9em} pre{white-space:pre-wrap;padding:14px 16px;border:1px solid var(--line);border-radius:10px}
    table{border-collapse:collapse;display:block;overflow:auto;font-size:.9em} td,th{border:1px solid var(--line);padding:6px 10px;text-align:left;vertical-align:top} iframe{max-width:100%}`);
  sh.adoptedStyleSheets = [css];
  const art = document.createElement('article'), head = document.createElement('header'), h = document.createElement('h1'), by = document.createElement('p');
  h.textContent = a.title || document.title; by.textContent = [a.byline, a.siteName || location.hostname, 'читати ' + Math.max(1, Math.round(a.length / 1100)) + ' хв'].filter(Boolean).join(', ');
  head.append(h, by); art.append(head, a.content); sh.append(art);
  window.__lumenOver = root.style.overflow; root.style.overflow = 'hidden'; (document.body || root).append(host); host.focus();
  for (const k in set) host.style.setProperty(k, set[k]);
  return 'ok';
})(SET)
