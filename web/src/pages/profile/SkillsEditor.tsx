import { NumberInput, Select, TextInput } from '@/components/form'
import { Repeatable } from '@/components/Repeatable'
import { skillLevels, type Skill } from '@/lib/types'

export function SkillsEditor({ skills, onChange }: { skills: Skill[]; onChange: (skills: Skill[]) => void }) {
  return (
    <Repeatable<Skill>
      title="Skills"
      description="Years, level and group are optional. Tailored resumes and scoring use them only when you fill them in. Skills with the same group, such as Backend, share one line on a tailored resume."
      items={skills}
      onChange={onChange}
      createItem={() => ({ name: '', years: null, level: null, group: '' })}
      rowClassName="grid grid-cols-2 items-end gap-2 sm:grid-cols-[2fr_1fr_1fr_1.5fr_5rem]"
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
          <TextInput label="Group" value={skill.group} onChange={(group) => update({ ...skill, group })} />
        </>
      )}
    />
  )
}
