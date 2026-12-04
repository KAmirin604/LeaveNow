import { useRef, useState } from 'react'
import { NumberInput, Select, TextInput } from '@/components/form'
import { dangerLink, secondaryButton } from '@/components/styles'
import { skillLevels, type Skill } from '@/lib/types'

/** One compact row per skill, so a long skills list stays scannable. */
export function SkillsEditor({ skills, onChange }: { skills: Skill[]; onChange: (skills: Skill[]) => void }) {
  const nextKey = useRef(skills.length)
  const [keys, setKeys] = useState(() => skills.map((_, index) => index))
  const update = (index: number, skill: Skill) => onChange(skills.map((s, i) => (i === index ? skill : s)))

  return (
    <fieldset className="space-y-2">
      <legend className="font-medium">Skills</legend>
      <p className="text-sm text-slate-600">
        Years and level are optional. Tailored resumes and scoring use them only when you fill them in.
      </p>
      {skills.map((skill, index) => (
        <div key={keys[index]} className="grid grid-cols-[2fr_1fr_1fr_auto] items-end gap-2" data-skill={skill.name}>
          <TextInput label="Skill" value={skill.name} onChange={(name) => update(index, { ...skill, name })} />
          <NumberInput label="Years" value={skill.years} onChange={(years) => update(index, { ...skill, years })} />
          <Select
            label="Level"
            value={skill.level}
            options={skillLevels}
            emptyLabel="Not set"
            onChange={(level) => update(index, { ...skill, level })}
          />
          <button
            type="button"
            className={`${dangerLink} pb-2`}
            onClick={() => {
              setKeys(keys.filter((_, i) => i !== index))
              onChange(skills.filter((_, i) => i !== index))
            }}
          >
            Remove
          </button>
        </div>
      ))}
      <button
        type="button"
        className={secondaryButton}
        onClick={() => {
          setKeys([...keys, nextKey.current++])
          onChange([...skills, { name: '', years: null, level: null }])
        }}
      >
        Add skill
      </button>
    </fieldset>
  )
}
