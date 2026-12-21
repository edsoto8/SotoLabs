// Text preview rendering for File Explorer.
//
// File contents are untrusted. They are only ever placed in the page with textContent and
// createElement/createTextNode: never innerHTML, never as a document, never executed. HTML, XML
// and SVG files are therefore shown as source text.
//
// Each line is one element; its number comes from a data attribute rendered by CSS ::before, so
// numbers are not part of selected/copied text and wrapping keeps the gutter aligned. The first
// lines render synchronously and the rest in idle-time chunks so a large file never blocks the
// page. Highlighting is a lightweight per-line tokenizer with a little carried state for block
// comments and triple-quoted strings; it is deliberately approximate.

const FIRST_CHUNK = 2000;
const CHUNK = 2000;
const MAX_HIGHLIGHT_LINE = 2000;   // longer lines are shown without highlighting
const MAX_FIND_MATCHES = 10000;
const MAX_HIGHLIGHT_RANGES = 5000;

const states = new WeakMap();     // host -> render state

// ---- languages -------------------------------------------------------------------------------

const words = s => new Set(s.split(/\s+/).filter(Boolean));

const LANGS = {
    csharp: {
        line: "//", block: ["/*", "*/"], quotes: "\"'", types: true, verbatim: true,
        kw: words(`abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double
            else enum event explicit extern false finally fixed float for foreach get goto if implicit in init int interface internal is lock long
            namespace new null object operator out override params private protected public readonly record ref required return sbyte sealed set short
            sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile
            when where while with yield nameof partial global value dynamic let from select orderby group into join on equals by ascending descending
            fun val func package import func defer go chan map range type fn impl mut pub use mod crate self super trait match loop
            def elif extends implements throws native transient synchronized`),
    },
    js: {
        line: "//", block: ["/*", "*/"], quotes: "\"'`", types: true,
        kw: words(`async await break case catch class const continue debugger default delete do else export extends false finally for from function
            get if import in instanceof let new null of return set static super switch this throw true try typeof undefined var void while with yield
            interface type enum implements private protected public readonly abstract declare namespace module keyof as is any unknown never string number boolean`),
    },
    sql: {
        line: "--", block: ["/*", "*/"], quotes: "'\"", ci: true,
        kw: words(`select from where and or not in is null like between join inner left right full outer cross on as group by order having union all
            insert into values update set delete create alter drop table view index procedure function trigger begin end declare if else while return
            case when then distinct top limit offset exists primary key foreign references default constraint unique with nolock go exec execute
            int bigint smallint tinyint bit decimal numeric money float real date datetime datetime2 time char varchar nchar nvarchar text ntext
            varbinary uniqueidentifier cast convert coalesce isnull count sum avg min max over partition row_number asc desc merge using matched output
            transaction commit rollback truncate schema database`),
    },
    powershell: {
        line: "#", block: ["<#", "#>"], quotes: "\"'", ci: true, vars: true,
        kw: words(`begin break catch class continue data define do dynamicparam else elseif end enum exit filter finally for foreach from function if in
            param process return switch throw trap try until using var while workflow true false null`),
    },
    python: {
        line: "#", quotes: "\"'", triple: true, types: true,
        kw: words(`and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None
            nonlocal not or pass raise return True try while with yield self print begin end module require puts unless until then do`),
    },
    shell: {
        line: "#", quotes: "\"'", vars: true, hashNeedsSpace: true,
        kw: words(`if then else elif fi for while until do done case esac in function return exit export local readonly set unset echo source alias
            FROM RUN CMD LABEL EXPOSE ENV ADD COPY ENTRYPOINT VOLUME USER WORKDIR ARG ONBUILD STOPSIGNAL HEALTHCHECK SHELL AS rem goto call setlocal endlocal`),
    },
    css: {
        block: ["/*", "*/"], quotes: "\"'", css: true,
        kw: words(`important media import supports keyframes font-face charset layer container`),
    },
};

// ---- tokenizer -------------------------------------------------------------------------------

const isIdentStart = c => /[A-Za-z_]/.test(c);
const IDENT = /[A-Za-z0-9_]/;
const NUMBER = /^(?:0[xX][0-9a-fA-F_]+|\d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?)[A-Za-z%]*/;

/** Returns [[className|null, text], ...] and updates state ({ block, triple }). */
export function tokenizeLine(line, lang, state) {
    switch (lang) {
        case "json": return tokenizeJson(line);
        case "xml":
        case "html": return tokenizeMarkup(line, state);
        case "yaml":
        case "ini": return tokenizeConfig(line, lang);
        case "markdown": return tokenizeMarkdown(line, state);
    }
    const def = LANGS[lang];
    return def ? tokenizeCode(line, def, state) : [[null, line]];
}

function pusher(out) {
    return (cls, text) => {
        if (!text) return;
        const last = out[out.length - 1];
        if (last && last[0] === cls) last[1] += text;
        else out.push([cls, text]);
    };
}

function tokenizeCode(line, def, state) {
    const out = [];
    const push = pusher(out);
    const n = line.length;
    let i = 0;

    if (state.block) {
        const end = line.indexOf(state.block, 0);
        if (end < 0) return [["t-com", line]];
        push("t-com", line.slice(0, end + state.block.length));
        i = end + state.block.length;
        state.block = null;
    }
    if (state.triple) {
        const end = line.indexOf(state.triple);
        if (end < 0) return [["t-str", line]];
        push("t-str", line.slice(0, end + 3));
        i = end + 3;
        state.triple = null;
    }

    while (i < n) {
        const c = line[i];
        if (def.block && line.startsWith(def.block[0], i)) {
            const end = line.indexOf(def.block[1], i + def.block[0].length);
            if (end < 0) {
                push("t-com", line.slice(i));
                state.block = def.block[1];
                return out;
            }
            push("t-com", line.slice(i, end + def.block[1].length));
            i = end + def.block[1].length;
            continue;
        }
        if (def.line && line.startsWith(def.line, i) && (!def.hashNeedsSpace || i === 0 || /\s/.test(line[i - 1]))) {
            push("t-com", line.slice(i));
            return out;
        }
        if (def.triple && (line.startsWith('"""', i) || line.startsWith("'''", i))) {
            const q = line.slice(i, i + 3);
            const end = line.indexOf(q, i + 3);
            if (end < 0) {
                push("t-str", line.slice(i));
                state.triple = q;
                return out;
            }
            push("t-str", line.slice(i, end + 3));
            i = end + 3;
            continue;
        }
        if (def.quotes.includes(c)) {
            const verbatim = def.verbatim && i > 0 && line[i - 1] === "@";
            let j = i + 1;
            while (j < n) {
                if (!verbatim && line[j] === "\\") {
                    j += 2;
                    continue;
                }
                if (line[j] === c) {
                    if (verbatim && line[j + 1] === c) {
                        j += 2;
                        continue;
                    }
                    break;
                }
                j++;
            }
            push("t-str", line.slice(i, Math.min(n, j + 1)));
            i = j + 1;
            continue;
        }
        if (def.vars && c === "$" && i + 1 < n && (IDENT.test(line[i + 1]) || line[i + 1] === "{")) {
            let j = i + 1;
            if (line[j] === "{") {
                const end = line.indexOf("}", j);
                j = end < 0 ? n : end + 1;
            } else {
                while (j < n && (IDENT.test(line[j]) || line[j] === ":")) j++;
            }
            push("t-type", line.slice(i, j));
            i = j;
            continue;
        }
        if (/[0-9]/.test(c) && (i === 0 || !IDENT.test(line[i - 1]))) {
            const m = NUMBER.exec(line.slice(i, i + 64));
            if (m) {
                push("t-num", m[0]);
                i += m[0].length;
                continue;
            }
        }
        if (def.css) {
            if (c === "#" && /[0-9a-fA-F]/.test(line[i + 1] ?? "")) {
                let j = i + 1;
                while (j < n && /[0-9a-fA-F]/.test(line[j])) j++;
                push("t-num", line.slice(i, j));
                i = j;
                continue;
            }
            if (c === "@" || c === "!") {
                let j = i + 1;
                while (j < n && /[-\w]/.test(line[j])) j++;
                push("t-kw", line.slice(i, j));
                i = j;
                continue;
            }
            if (/[-A-Za-z_]/.test(c)) {
                let j = i;
                while (j < n && /[-\w]/.test(line[j])) j++;
                const word = line.slice(i, j);
                let k = j;
                while (k < n && line[k] === " ") k++;
                let b = i - 1;
                while (b >= 0 && line[b] === " ") b--;
                // A property is "name:" at the start of a declaration (line start, after '{' or ';').
                const declStart = b < 0 || line[b] === "{" || line[b] === ";";
                push(line[k] === ":" && declStart ? "t-attr" : null, word);
                i = j;
                continue;
            }
            push(/[{}();:,]/.test(c) ? "t-punct" : null, c);
            i++;
            continue;
        }
        if (isIdentStart(c) || (c === "@" && isIdentStart(line[i + 1] ?? ""))) {
            let j = i + 1;
            while (j < n && IDENT.test(line[j])) j++;
            const word = line.slice(i, j);
            const key = def.ci ? word.toLowerCase() : word;
            if (def.kw.has(key) || (def.ci && def.kw.has(word))) push("t-kw", word);
            else if (def.types && /^[A-Z][A-Za-z0-9_]*[a-z]/.test(word)) push("t-type", word);
            else push(null, word);
            i = j;
            continue;
        }
        push(/[{}()[\];,]/.test(c) ? "t-punct" : null, c);
        i++;
    }
    return out;
}

function tokenizeJson(line) {
    const out = [];
    const push = pusher(out);
    const n = line.length;
    let i = 0;
    while (i < n) {
        const c = line[i];
        if (c === '"') {
            let j = i + 1;
            while (j < n && line[j] !== '"') j += line[j] === "\\" ? 2 : 1;
            const text = line.slice(i, Math.min(n, j + 1));
            let k = j + 1;
            while (k < n && /\s/.test(line[k])) k++;
            push(line[k] === ":" ? "t-attr" : "t-str", text);
            i = j + 1;
            continue;
        }
        if (/[-0-9]/.test(c)) {
            const m = /^-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?/.exec(line.slice(i, i + 64));
            if (m) {
                push("t-num", m[0]);
                i += m[0].length;
                continue;
            }
        }
        if (line.startsWith("true", i) || line.startsWith("null", i)) {
            push("t-kw", line.slice(i, i + 4));
            i += 4;
            continue;
        }
        if (line.startsWith("false", i)) {
            push("t-kw", "false");
            i += 5;
            continue;
        }
        if (line.startsWith("//", i)) {
            push("t-com", line.slice(i));
            break;
        }
        push(/[{}[\],:]/.test(c) ? "t-punct" : null, c);
        i++;
    }
    return out;
}

function tokenizeMarkup(line, state) {
    const out = [];
    const push = pusher(out);
    const n = line.length;
    let i = 0;
    if (state.block) {
        const end = line.indexOf("-->");
        if (end < 0) return [["t-com", line]];
        push("t-com", line.slice(0, end + 3));
        i = end + 3;
        state.block = null;
    }
    while (i < n) {
        if (line.startsWith("<!--", i)) {
            const end = line.indexOf("-->", i + 4);
            if (end < 0) {
                push("t-com", line.slice(i));
                state.block = "-->";
                return out;
            }
            push("t-com", line.slice(i, end + 3));
            i = end + 3;
            continue;
        }
        if (state.inTag || (line[i] === "<" && /[/!?A-Za-z]/.test(line[i + 1] ?? ""))) {
            if (!state.inTag) {
                let j = i + 1;
                while (j < n && /[/!?\w:.-]/.test(line[j])) j++;
                push("t-tag", line.slice(i, j));
                i = j;
                state.inTag = true;
            }
            // Attributes until '>' (possibly on later lines).
            while (i < n) {
                const c = line[i];
                if (c === ">" || (c === "/" && line[i + 1] === ">") || (c === "?" && line[i + 1] === ">")) {
                    const len = c === ">" ? 1 : 2;
                    push("t-tag", line.slice(i, i + len));
                    i += len;
                    state.inTag = false;
                    break;
                }
                if (c === '"' || c === "'") {
                    const end = line.indexOf(c, i + 1);
                    const stop = end < 0 ? n : end + 1;
                    push("t-str", line.slice(i, stop));
                    i = stop;
                    continue;
                }
                if (/[\w@:.-]/.test(c)) {
                    let j = i;
                    while (j < n && /[\w@:.-]/.test(line[j])) j++;
                    push("t-attr", line.slice(i, j));
                    i = j;
                    continue;
                }
                push(c === "=" ? "t-punct" : null, c);
                i++;
            }
            continue;
        }
        if (line[i] === "&") {
            const m = /^&#?\w+;/.exec(line.slice(i, i + 12));
            if (m) {
                push("t-num", m[0]);
                i += m[0].length;
                continue;
            }
        }
        push(null, line[i]);
        i++;
    }
    return out;
}

function tokenizeConfig(line, lang) {
    const trimmed = line.trimStart();
    const indent = line.slice(0, line.length - trimmed.length);
    if (trimmed.startsWith("#") || (lang === "ini" && trimmed.startsWith(";"))) return [[null, indent], ["t-com", trimmed]];
    if (lang === "ini" && /^\[.*\]\s*$/.test(trimmed)) return [[null, indent], ["t-tag", trimmed]];
    if (lang === "yaml" && /^(---|\.\.\.)\s*$/.test(trimmed)) return [[null, indent], ["t-punct", trimmed]];
    const out = [];
    const push = pusher(out);
    push(null, indent);
    let rest = trimmed;
    if (lang === "yaml" && rest.startsWith("- ")) {
        push("t-punct", "- ");
        rest = rest.slice(2);
    }
    const sep = lang === "yaml" ? /^([^:#'"\s][^:#]*?)(\s*:)(\s|$)/ : /^([^=:#;]+?)(\s*[=:])/;
    const m = sep.exec(rest);
    if (m) {
        push("t-attr", m[1]);
        push("t-punct", m[2]);
        rest = rest.slice(m[1].length + m[2].length);
    }
    const value = rest.trim();
    const lead = rest.slice(0, rest.length - rest.trimStart().length);
    push(null, lead);
    const commentAt = value.search(/\s#/);
    const main = commentAt >= 0 ? value.slice(0, commentAt) : value;
    const comment = commentAt >= 0 ? value.slice(commentAt) : "";
    if (/^(["']).*\1$/.test(main)) push("t-str", main);
    else if (/^-?\d+(\.\d+)?$/.test(main)) push("t-num", main);
    else if (/^(true|false|yes|no|on|off|null|~)$/i.test(main)) push("t-kw", main);
    else if (/^[&*!|>]/.test(main)) push("t-type", main);
    else push(null, main);
    push("t-com", comment);
    push(null, rest.slice(lead.length + value.length));
    return out;
}

function tokenizeMarkdown(line, state) {
    if (/^\s*(```|~~~)/.test(line)) {
        state.fence = !state.fence;
        return [["t-str", line]];
    }
    if (state.fence) return [["t-str", line]];
    if (/^#{1,6}\s/.test(line)) return [["t-kw", line]];
    if (/^\s*>/.test(line)) return [["t-com", line]];
    const out = [];
    const push = pusher(out);
    const bullet = /^(\s*)([-*+]|\d+\.)\s/.exec(line);
    let i = 0;
    if (bullet) {
        push(null, bullet[1]);
        push("t-punct", bullet[2]);
        i = bullet[1].length + bullet[2].length;
    }
    const n = line.length;
    while (i < n) {
        const c = line[i];
        if (c === "`") {
            const end = line.indexOf("`", i + 1);
            if (end > i) {
                push("t-str", line.slice(i, end + 1));
                i = end + 1;
                continue;
            }
        }
        if (c === "[") {
            const m = /^\[[^\]]*\]\([^)]*\)/.exec(line.slice(i));
            if (m) {
                push("t-attr", m[0]);
                i += m[0].length;
                continue;
            }
        }
        if ((c === "*" || c === "_") && line[i + 1] === c) {
            const end = line.indexOf(c + c, i + 2);
            if (end > i) {
                push("t-type", line.slice(i, end + 2));
                i = end + 2;
                continue;
            }
        }
        push(null, c);
        i++;
    }
    return out;
}

// ---- rendering -------------------------------------------------------------------------------

function splitLines(text) {
    const lines = text.split(/\r\n|\r|\n/);
    if (lines.length > 1 && lines[lines.length - 1] === "") lines.pop();
    return lines;
}

function cancelPending(state) {
    if (!state?.pending) return;
    if (state.pendingIdle && typeof cancelIdleCallback === "function") cancelIdleCallback(state.pending);
    else clearTimeout(state.pending);
    state.pending = null;
}

function buildLine(state, index) {
    const line = state.lines[index];
    const el = document.createElement("div");
    el.className = "pv-line";
    el.dataset.n = String(index + 1);
    const code = document.createElement("span");
    code.className = "pv-code";
    if (state.lang && state.highlight && line.length <= MAX_HIGHLIGHT_LINE) {
        for (const [cls, text] of tokenizeLine(line, state.lang, state.tokenState)) {
            if (cls) {
                const span = document.createElement("span");
                span.className = cls;
                span.textContent = text;
                code.appendChild(span);
            } else {
                code.appendChild(document.createTextNode(text));
            }
        }
    } else {
        code.textContent = line;
    }
    el.appendChild(code);
    return el;
}

function renderUntil(state, end) {
    end = Math.min(end, state.limit);
    if (state.rendered >= end) return;
    const fragment = document.createDocumentFragment();
    for (let i = state.rendered; i < end; i++) {
        const el = buildLine(state, i);
        state.lineEls[i] = el;
        fragment.appendChild(el);
    }
    state.container.insertBefore(fragment, state.tail);
    state.rendered = end;
}

function schedule(state) {
    if (state.rendered >= state.limit || state.disposed) return;
    const step = () => {
        state.pending = null;
        if (state.disposed) return;
        renderUntil(state, state.rendered + CHUNK);
        if (state.find) applyHighlights(state);
        schedule(state);
    };
    if (typeof requestIdleCallback === "function") {
        state.pendingIdle = true;
        state.pending = requestIdleCallback(step, { timeout: 200 });
    } else {
        state.pendingIdle = false;
        state.pending = setTimeout(step, 16);
    }
}

/**
 * Renders text into host. options: { lineNumbers, wrap, highlight, language, fontSize, maxLines }.
 * Returns { lines, shown } (shown < lines when maxLines cut the file).
 */
export function renderText(host, text, options) {
    dispose(host);
    const lines = splitLines(text ?? "");
    const limit = Math.min(lines.length, Math.max(1, options?.maxLines ?? 200000));
    const container = document.createElement("div");
    container.className = "pv-lines";
    const tail = document.createElement("div");
    tail.className = "pv-tail";
    if (limit < lines.length) tail.textContent = `… ${(lines.length - limit).toLocaleString()} more lines not shown`;
    container.appendChild(tail);
    const state = {
        host, container, tail, lines, limit,
        lineEls: new Array(limit),
        rendered: 0,
        lang: options?.language || "",
        highlight: options?.highlight !== false,
        tokenState: {},
        pending: null,
        disposed: false,
        find: null,
    };
    states.set(host, state);
    setOptions(host, options);
    host.textContent = "";
    host.appendChild(container);
    renderUntil(state, FIRST_CHUNK);
    schedule(state);
    return { lines: lines.length, shown: limit };
}

/** Applies display options that don't need re-rendering. */
export function setOptions(host, options) {
    if (!host || !options) return;
    host.classList.toggle("pv-wrap", !!options.wrap);
    host.classList.toggle("pv-nums", options.lineNumbers !== false);
    if (options.fontSize) host.style.setProperty("--pv-font-size", `${options.fontSize}px`);
    const state = states.get(host);
    if (state) {
        const digits = String(state.lines.length).length;
        host.style.setProperty("--pv-gutter", `${Math.max(2, digits) + 1}ch`);
    }
}

export function dispose(host) {
    const state = states.get(host);
    if (!state) return;
    state.disposed = true;
    cancelPending(state);
    clearHighlights(state);
    states.delete(host);
}

// ---- find ------------------------------------------------------------------------------------

const highlightsSupported = () => typeof CSS !== "undefined" && !!CSS.highlights && typeof Highlight === "function";

function clearHighlights(state) {
    if (!highlightsSupported() || !state?.find) return;
    // Only remove highlights this host created.
    if (state.find.owner === CSS.highlights.get("sx-find")?.__owner) CSS.highlights.delete("sx-find");
    if (state.find.owner === CSS.highlights.get("sx-find-current")?.__owner) CSS.highlights.delete("sx-find-current");
}

function rangeFor(lineEl, start, length) {
    const code = lineEl?.lastChild;
    if (!code) return null;
    const walker = document.createTreeWalker(code, NodeFilter.SHOW_TEXT);
    let offset = 0;
    let startNode = null, startOffset = 0, endNode = null, endOffset = 0;
    const end = start + length;
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        const len = node.nodeValue.length;
        if (!startNode && start <= offset + len) {
            startNode = node;
            startOffset = start - offset;
        }
        if (startNode && end <= offset + len) {
            endNode = node;
            endOffset = end - offset;
            break;
        }
        offset += len;
    }
    if (!startNode || !endNode) return null;
    const range = document.createRange();
    range.setStart(startNode, startOffset);
    range.setEnd(endNode, endOffset);
    return range;
}

function applyHighlights(state) {
    const find = state.find;
    if (!find || !highlightsSupported()) return;
    const all = new Highlight();
    let added = 0;
    for (const m of find.matches) {
        if (added >= MAX_HIGHLIGHT_RANGES) break;
        if (m.line >= state.rendered) break;
        const r = rangeFor(state.lineEls[m.line], m.start, m.length);
        if (r) {
            all.add(r);
            added++;
        }
    }
    all.__owner = find.owner;
    CSS.highlights.set("sx-find", all);
    const current = find.matches[find.index];
    if (current && current.line < state.rendered) {
        const r = rangeFor(state.lineEls[current.line], current.start, current.length);
        if (r) {
            const h = new Highlight(r);
            h.__owner = find.owner;
            CSS.highlights.set("sx-find-current", h);
        }
    }
}

let findOwner = 0;

/** Finds all occurrences; returns { count, index, capped }. index is -1 when nothing matched. */
export function find(host, query, options) {
    const state = states.get(host);
    if (!state) return { count: 0, index: -1, capped: false };
    clearHighlights(state);
    if (!query) {
        state.find = null;
        return { count: 0, index: -1, capped: false };
    }
    const matchCase = !!options?.matchCase;
    const needle = matchCase ? query : query.toLowerCase();
    const matches = [];
    let capped = false;
    for (let line = 0; line < state.limit && !capped; line++) {
        const text = matchCase ? state.lines[line] : state.lines[line].toLowerCase();
        let at = text.indexOf(needle);
        while (at >= 0) {
            matches.push({ line, start: at, length: needle.length });
            if (matches.length >= MAX_FIND_MATCHES) {
                capped = true;
                break;
            }
            at = text.indexOf(needle, at + Math.max(1, needle.length));
        }
    }
    state.find = { matches, index: matches.length ? 0 : -1, owner: ++findOwner };
    if (matches.length) reveal(state);
    return { count: matches.length, index: state.find.index, capped };
}

function reveal(state) {
    const m = state.find.matches[state.find.index];
    if (!m) return;
    // Make sure the target line exists even if idle rendering hasn't reached it yet.
    renderUntil(state, m.line + 1);
    applyHighlights(state);
    const el = state.lineEls[m.line];
    el?.scrollIntoView({ block: "center", inline: "nearest" });
    if (!highlightsSupported()) {
        const r = rangeFor(el, m.start, m.length);
        if (r) {
            const sel = window.getSelection();
            sel?.removeAllRanges();
            sel?.addRange(r);
        }
    }
}

function step(host, delta) {
    const state = states.get(host);
    const find = state?.find;
    if (!find || !find.matches.length) return { count: 0, index: -1 };
    find.index = (find.index + delta + find.matches.length) % find.matches.length;
    reveal(state);
    return { count: find.matches.length, index: find.index };
}

export function findNext(host) {
    return step(host, 1);
}

export function findPrev(host) {
    return step(host, -1);
}

export function clearFind(host) {
    const state = states.get(host);
    if (!state) return;
    clearHighlights(state);
    state.find = null;
}

// ---- misc ------------------------------------------------------------------------------------

/** Copies text to the clipboard; returns true on success. */
export async function copyText(text) {
    try {
        if (navigator.clipboard?.writeText) {
            await navigator.clipboard.writeText(text ?? "");
            return true;
        }
    } catch {
        // fall through to the legacy path
    }
    const area = document.createElement("textarea");
    area.value = text ?? "";
    area.setAttribute("readonly", "");
    area.style.position = "fixed";
    area.style.opacity = "0";
    const previous = document.activeElement;
    document.body.appendChild(area);
    area.select();
    let ok = false;
    try {
        ok = document.execCommand("copy");
    } catch {
        ok = false;
    }
    area.remove();
    previous?.focus?.();
    return ok;
}

/** Natural size of an image, waiting for it to load (up to 10 s). */
export async function imageInfo(img) {
    if (!img) return { width: 0, height: 0 };
    if (!img.complete) {
        await new Promise(resolve => {
            const done = () => resolve();
            img.addEventListener("load", done, { once: true });
            img.addEventListener("error", done, { once: true });
            setTimeout(done, 10_000);
        });
    }
    return { width: img.naturalWidth || 0, height: img.naturalHeight || 0 };
}

export function focus(element) {
    element?.focus?.({ preventScroll: true });
}
