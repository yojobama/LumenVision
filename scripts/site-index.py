#!/usr/bin/env python3
"""Build the docs site's search index (site/assets/search-index.json).

Gives every h2/h3 in site/*.html an id (when it lacks one) and writes one index entry per section: page, heading,
anchor and plain text. The docs workflow runs this before publishing; run it locally after editing a page.
"""
import glob, html, json, os, re, sys

SITE = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'site')
SKIP = {'404.html'}


def slug(text):
    s = re.sub(r'[^a-z0-9]+', '-', html.unescape(re.sub(r'<[^>]+>', '', text)).lower()).strip('-')
    return s or 'section'


def plain(fragment):
    fragment = re.sub(r'<(script|style|svg|figcaption)\b.*?</\1>', ' ', fragment, flags=re.S)
    fragment = re.sub(r'<[^>]+>', ' ', fragment)
    return re.sub(r'\s+', ' ', html.unescape(fragment)).strip()


def main():
    entries = []
    for path in sorted(glob.glob(os.path.join(SITE, '*.html'))):
        name = os.path.basename(path)
        if name in SKIP:
            continue
        text = open(path, encoding='utf-8').read()
        used = set(re.findall(r'\bid="([^"]+)"', text))

        def add_id(m):
            if 'id=' in m.group(2):
                return m.group(0)
            base = slug(m.group(3))
            ident, n = base, 2
            while ident in used:
                ident, n = f'{base}-{n}', n + 1
            used.add(ident)
            return f'<{m.group(1)}{m.group(2)} id="{ident}">{m.group(3)}</{m.group(1)}>'

        text2 = re.sub(r'<(h[23])([^>]*)>(.*?)</\1>', add_id, text, flags=re.S)
        if text2 != text:
            open(path, 'w', encoding='utf-8', newline='\n').write(text2)
        text = text2

        title = plain(re.search(r'<title>(.*?)</title>', text, re.S).group(1)).split(' · ')[0]
        main = re.search(r'<main[^>]*>(.*?)</main>', text, re.S).group(1)
        parts = re.split(r'(<h[23][^>]*>.*?</h[23]>)', main, flags=re.S)
        intro = plain(parts[0])
        entries.append({'p': name, 't': title, 'h': '', 'a': '', 'x': intro})
        for i in range(1, len(parts), 2):
            m = re.match(r'<h[23]([^>]*)>(.*?)</h[23]>', parts[i], re.S)
            ident = re.search(r'id="([^"]+)"', m.group(1)).group(1)
            entries.append({'p': name, 't': title, 'h': plain(m.group(2)), 'a': ident, 'x': plain(parts[i + 1])})
    out = os.path.join(SITE, 'assets', 'search-index.json')
    with open(out, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(entries, f, ensure_ascii=False, separators=(',', ':'))
    print(f'{len(entries)} sections, {os.path.getsize(out) // 1024} KB', file=sys.stderr)


if __name__ == '__main__':
    main()
