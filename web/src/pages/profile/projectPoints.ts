// Keep the existing string format. Older descriptions used unmarked lines for details.
export function points(value: string) {
  return value.split(/\r?\n/).map((line, index) => ({
    nested: index > 0 && !line.trimStart().startsWith('•'),
    text: line.replace(/^\s*[•○] ?/, ''),
  }))
}

type Point = ReturnType<typeof points>[number]

export function serialize(rows: Point[]) {
  return rows.map(({ nested, text }, i) => i === 0 ? text : (nested ? '○ ' : '• ') + text).join('\n')
}

export function cleanDescription(value: string) {
  return serialize(points(value).filter((row) => row.text.trim()))
}

// Keep each main point and its details together under one resume index.
export function bulletGroups(value: string) {
  return value.split('\n• ').map((group) => group.replaceAll('\n○ ', '\n'))
}
