// Splits a Bash command into the segments that each run one command. A guard against a habit, not a security
// boundary: it drops heredoc bodies, quoted text, and comments, so `sh -c '...'` and `$(...)` in double quotes go through.
// With keepQuotedText, quoted text stays in its segment in double quotes, with a space for each quote and command
// boundary in it, so that a hook can read a quoted argument as one word.
const heredocBody = /<<-?\s*\\?(['"]?)([\w.-]+)\1(.*)\n[\s\S]*?\n[ \t]*\2[ \t]*$/gm
const escapeQuoteOrComment = /\\[\s\S]|'[^']*'|"(?:\\[\s\S]|[^"\\])*"|(?<!\S)#.*/g
const commandBoundary = /[;&|()`\n]|\s-exec(?:dir)?\s/

function mask(text, keepQuotedText) {
  if (text === '\\\n') return ' '
  if (text.startsWith('#')) return ''
  if (keepQuotedText && /^['"]/.test(text)) return `"${text.slice(1, -1).replace(/[;&|()`\n\\'"]/g, ' ')}"`
  return '""'
}

export function commandSegments(command, { keepQuotedText = false } = {}) {
  return command
    .replace(heredocBody, '$3')
    .replace(escapeQuoteOrComment, (text) => mask(text, keepQuotedText))
    .split(commandBoundary)
}
