import { useId } from 'react'
import { NumberInput, Select, TextInput } from '@/components/form'
import { Repeatable } from '@/components/Repeatable'
import { skillLevels, type Skill } from '@/lib/types'

export function SkillsEditor({ skills, onChange }: { skills: Skill[]; onChange: (skills: Skill[]) => void }) {
  const groupList = useId()
  const groups = new Map<string, string>()
  for (const skill of skills) {
    const name = (skill.group ?? '').trim()
    const key = name.toLowerCase()
    if (name && !groups.has(key)) groups.set(key, name)
  }

  return (
    <>
      <datalist id={groupList}>
        {Array.from(groups, ([key, name]) => <option key={key} value={name} />)}
      </datalist>
      <Repeatable<Skill>
        title="Skills"
        description="Years, level and group are optional. Skills in the same group share a line on tailored resumes."
        items={skills}
        onChange={onChange}
        createItem={() => ({ name: '', years: null, level: null, group: '' })}
        rowClassName="skill-row grid grid-cols-2 items-end gap-3 sm:grid-cols-[2fr_0.75fr_1.25fr_1.5fr_2.5rem]"
        renderItem={(skill, update) => (
          <>
            <TextInput label="Skill" value={skill.name} onChange={(name) => update({ ...skill, name })} />
            <NumberInput label="Years" value={skill.years} onChange={(years) => update({ ...skill, years })} />
            <Select
              label="Level"
              value={skill.level}
              options={skillLevels}
              emptyLabel="Not set"
              onChange={(level) => update({ ...skill, level })}
            />
            <TextInput label="Group" list={groupList} value={skill.group} onChange={(group) => update({ ...skill, group })} />
          </>
        )}
      />
    </>
  )
}
