// Textarea manipulation for MarkdownToolbar.razor. Kept as plain DOM operations (not Blazor JS
// interop return values) — every function ends by dispatching a real "input" event, which
// Blazor's own event delegation picks up exactly like a keystroke, so the existing @oninput
// binding on the textarea (and therefore the Body/BodyChanged two-way bind) updates normally
// with no separate C#-side plumbing needed.

function fireInput(textarea) {
    textarea.focus();
    textarea.dispatchEvent(new Event('input', { bubbles: true }));
}

export function wrapSelection(textarea, before, after, placeholder) {
    const start = textarea.selectionStart;
    const end = textarea.selectionEnd;
    const value = textarea.value;
    const selected = value.slice(start, end) || placeholder;

    textarea.value = value.slice(0, start) + before + selected + after + value.slice(end);

    const selStart = start + before.length;
    textarea.setSelectionRange(selStart, selStart + selected.length);
    fireInput(textarea);
}

export function insertAtCursor(textarea, text) {
    const start = textarea.selectionStart;
    const end = textarea.selectionEnd;
    const value = textarea.value;

    textarea.value = value.slice(0, start) + text + value.slice(end);

    const pos = start + text.length;
    textarea.setSelectionRange(pos, pos);
    fireInput(textarea);
}

// Toggles a line prefix (list marker) across every selected line. If every non-blank selected
// line already has the prefix, it's removed from all of them; otherwise it's added to all of
// them. addPrefix/hasPrefix/stripPrefix let bullet and ordered lists share this one routine.
function toggleLinePrefix(textarea, addPrefix, hasPrefix, stripPrefix) {
    const start = textarea.selectionStart;
    const end = textarea.selectionEnd;
    const value = textarea.value;

    const lineStart = value.lastIndexOf('\n', start - 1) + 1;
    const searchFrom = end > start ? end - 1 : end;
    let lineEnd = value.indexOf('\n', searchFrom);
    if (lineEnd === -1) {
        lineEnd = value.length;
    }

    const lines = value.slice(lineStart, lineEnd).split('\n');
    const nonBlank = lines.filter(l => l.trim() !== '');
    const allPrefixed = nonBlank.length > 0 && nonBlank.every(hasPrefix);

    const newLines = lines.map(l => (l.trim() === '' ? l : (allPrefixed ? stripPrefix(l) : addPrefix(l))));
    const newBlock = newLines.join('\n');

    textarea.value = value.slice(0, lineStart) + newBlock + value.slice(lineEnd);
    textarea.setSelectionRange(lineStart, lineStart + newBlock.length);
    fireInput(textarea);
}

export function toggleBulletList(textarea) {
    toggleLinePrefix(textarea, l => '- ' + l, l => /^-\s/.test(l), l => l.replace(/^-\s/, ''));
}

export function toggleOrderedList(textarea) {
    // Every inserted line uses "1. " — CommonMark renders an ordered list's numbering from the
    // first item regardless of the literal digits used for later items, so this still displays
    // as 1, 2, 3, … without this code needing to track a running count.
    toggleLinePrefix(textarea, l => '1. ' + l, l => /^\d+\.\s/.test(l), l => l.replace(/^\d+\.\s/, ''));
}

// How far below the top of the textarea's text the line starting at `position` is, soft wraps included. A textarea can't
// be asked, so a copy of the text is laid out in a hidden div with the same metrics and width.
function textTop(textarea, position) {
    const style = getComputedStyle(textarea);
    const copy = document.createElement('div');
    for (const property of ['fontFamily', 'fontSize', 'fontStyle', 'fontWeight', 'letterSpacing', 'lineHeight', 'overflowWrap',
        'paddingLeft', 'paddingRight', 'paddingTop', 'tabSize', 'textIndent', 'textTransform', 'whiteSpace', 'wordBreak', 'wordSpacing']) {
        copy.style[property] = style[property];
    }

    // clientWidth leaves out the textarea's own scrollbar, if it has one.
    Object.assign(copy.style, { position: 'absolute', top: '0', left: '0', visibility: 'hidden', boxSizing: 'border-box', width: `${textarea.clientWidth}px` });
    copy.textContent = textarea.value.slice(0, position);
    const marker = copy.appendChild(document.createElement('span'));
    marker.textContent = textarea.value.slice(position).split('\n', 1)[0] || '\u200b';
    document.body.append(copy);
    const top = marker.offsetTop;
    copy.remove();
    return top;
}

// Puts the caret at the start of a line (0-based) and brings it into view, a third of the way down, for the outline.
export function revealLine(textarea, line) {
    const value = textarea.value;
    let start = 0;
    for (let i = 0; i < line; i++) {
        const next = value.indexOf('\n', start);
        if (next === -1) {
            break;
        }

        start = next + 1;
    }

    textarea.focus({ preventScroll: true });
    textarea.setSelectionRange(start, start);

    const top = textTop(textarea, start);

    // Without field-sizing the textarea has a fixed height and scrolls inside itself; one that grows with its text can't.
    textarea.scrollTop = Math.max(0, top - textarea.clientHeight / 3);

    // Then whatever scrolls around it: the nearest scrolling ancestor (the page, in the shell), else the window.
    const caret = textarea.getBoundingClientRect().top + textarea.clientTop + top - textarea.scrollTop;
    let box = textarea.parentElement;
    while (box && !(box.scrollHeight > box.clientHeight && /auto|scroll/.test(getComputedStyle(box).overflowY))) {
        box = box.parentElement;
    }

    if (box) {
        box.scrollTop += caret - box.getBoundingClientRect().top - box.clientHeight / 3;
    } else {
        window.scrollBy(0, caret - window.innerHeight / 3);
    }
}
