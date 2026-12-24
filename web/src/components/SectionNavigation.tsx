import { useEffect, useRef, useState } from 'react'

export function SectionNavigation({
  label,
  sections,
}: {
  label: string
  sections: readonly (readonly [string, string])[]
}) {
  const first = sections[0][0]
  const last = sections[sections.length - 1][0]
  const bar = useRef<HTMLElement>(null)
  const [active, setActive] = useState(first)
  const target = useRef<string | null>(null)

  useEffect(() => {
    function sync() {
      const bottom = window.scrollY > 0 && window.scrollY + window.innerHeight >= document.documentElement.scrollHeight - 2
      const offset = (bar.current?.offsetHeight ?? 0) + 24
      const current = sections.findLast(([id]) => {
        const section = document.getElementById(id)
        return section && section.getBoundingClientRect().top <= offset
      })
      // Several short sections can share the same final scroll position.
      if (bottom) {
        setActive(target.current ?? last)
      } else {
        target.current = null
        setActive(current?.[0] ?? first)
      }
    }

    sync()
    window.addEventListener('scroll', sync, { passive: true })
    window.addEventListener('resize', sync)
    const observer = new ResizeObserver(sync)
    observer.observe(document.body)
    return () => {
      window.removeEventListener('scroll', sync)
      window.removeEventListener('resize', sync)
      observer.disconnect()
    }
  }, [first, last, sections])

  useEffect(() => {
    const nav = bar.current
    const button = nav?.querySelector<HTMLElement>('[aria-current]')
    if (nav && button) nav.scrollLeft = button.offsetLeft - (nav.clientWidth - button.offsetWidth) / 2
  }, [active])

  return (
    <nav
      ref={bar}
      aria-label={label}
      className="sticky top-0 z-10 flex justify-between overflow-x-auto border-b border-slate-200 bg-slate-50 [scrollbar-width:none]"
    >
      {sections.map(([id, label]) => (
        <button
          key={id}
          type="button"
          aria-current={active === id ? 'location' : undefined}
          className="shrink-0 cursor-pointer border-b-2 border-transparent px-3 py-3 text-sm font-medium text-slate-600 hover:text-slate-950 focus-visible:outline-offset-[-3px] aria-[current]:border-slate-900 aria-[current]:font-semibold aria-[current]:text-slate-950"
          onClick={() => {
            const section = document.getElementById(id)
            target.current = id
            setActive(id)
            section?.focus({ preventScroll: true })
            section?.scrollIntoView({ block: 'start' })
          }}
        >
          {label}
        </button>
      ))}
    </nav>
  )
}
