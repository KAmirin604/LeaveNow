import { useMutation } from '@tanstack/react-query'
import { ErrorText, ListTextArea, TextArea, TextInput } from '@/components/form'
import { Repeatable } from '@/components/Repeatable'
import { card, primaryButton } from '@/components/styles'
import { saveProfile } from '@/lib/endpoints'
import { SkillsEditor } from './SkillsEditor'
import type { ContactInfo, ProfileData, ProfileResponse } from '@/lib/types'

function hasContent(row: object) {
  return Object.values(row).some((value) => {
    if (Array.isArray(value)) return value.length > 0
    if (typeof value === 'string') return value.trim() !== ''
    return value != null
  })
}

export function ProfileForm({
  profile,
  setProfile,
  onSaved,
}: {
  profile: ProfileData
  setProfile: (data: ProfileData) => void
  onSaved: (profile: ProfileResponse) => void
}) {
  const save = useMutation({ mutationKey: ['profile', 'save'], mutationFn: saveProfile, onSuccess: onSaved })
  const setContact = (field: keyof ContactInfo, value: string) =>
    setProfile({ ...profile, contact: { ...profile.contact, [field]: value } })

  return (
    <form
      className={`${card} space-y-6`}
      onSubmit={(e) => {
        e.preventDefault()
        save.mutate({
          ...profile,
          skills: profile.skills.filter(hasContent),
          roles: profile.roles.filter(hasContent),
          education: profile.education.filter(hasContent),
          projects: profile.projects.filter(hasContent),
          languages: profile.languages.filter(hasContent),
        })
      }}
    >
      <fieldset className="grid gap-3 sm:grid-cols-2">
        <legend className="mb-2 font-medium">Contact</legend>
        <TextInput label="Full name" value={profile.contact.fullName} onChange={(v) => setContact('fullName', v)} />
        <TextInput label="Email" type="email" value={profile.contact.email} onChange={(v) => setContact('email', v)} />
        <TextInput label="Phone" value={profile.contact.phone} onChange={(v) => setContact('phone', v)} />
        <TextInput label="Location" value={profile.contact.location} onChange={(v) => setContact('location', v)} />
        <TextInput
          label="LinkedIn URL"
          value={profile.contact.linkedInUrl}
          onChange={(v) => setContact('linkedInUrl', v)}
        />
      </fieldset>

      <TextArea label="Summary" value={profile.summary} onChange={(summary) => setProfile({ ...profile, summary })} />

      <SkillsEditor skills={profile.skills} onChange={(skills) => setProfile({ ...profile, skills })} />

      <Repeatable
        title="Experience"
        items={profile.roles}
        onChange={(roles) => setProfile({ ...profile, roles })}
        createItem={() => ({ title: '', company: '', location: '', startDate: '', endDate: '', bullets: [] })}
        renderItem={(role, update) => (
          <>
            <div className="grid gap-2 sm:grid-cols-2">
              <TextInput label="Title" value={role.title} onChange={(title) => update({ ...role, title })} />
              <TextInput label="Company" value={role.company} onChange={(company) => update({ ...role, company })} />
              <TextInput label="Location" value={role.location} onChange={(location) => update({ ...role, location })} />
              <div className="grid grid-cols-2 gap-2">
                <TextInput
                  label="Start (YYYY-MM)"
                  value={role.startDate}
                  onChange={(startDate) => update({ ...role, startDate })}
                />
                <TextInput
                  label="End (YYYY-MM or Present)"
                  value={role.endDate}
                  onChange={(endDate) => update({ ...role, endDate })}
                />
              </div>
            </div>
            <ListTextArea
              label="Bullets (one per line)"
              rows={5}
              initialValue={role.bullets}
              onChange={(bullets) => update({ ...role, bullets })}
            />
          </>
        )}
      />

      <Repeatable
        title="Education"
        items={profile.education}
        onChange={(education) => setProfile({ ...profile, education })}
        createItem={() => ({ institution: '', qualification: '', startDate: '', endDate: '', details: '' })}
        renderItem={(entry, update) => (
          <div className="grid gap-2 sm:grid-cols-2">
            <TextInput
              label="Institution"
              value={entry.institution}
              onChange={(institution) => update({ ...entry, institution })}
            />
            <TextInput
              label="Qualification"
              value={entry.qualification}
              onChange={(qualification) => update({ ...entry, qualification })}
            />
            <TextInput label="Start" value={entry.startDate} onChange={(startDate) => update({ ...entry, startDate })} />
            <TextInput label="End" value={entry.endDate} onChange={(endDate) => update({ ...entry, endDate })} />
            <TextInput label="Details" value={entry.details} onChange={(details) => update({ ...entry, details })} />
          </div>
        )}
      />

      <Repeatable
        title="Projects"
        items={profile.projects}
        onChange={(projects) => setProfile({ ...profile, projects })}
        createItem={() => ({ name: '', organization: '', description: '', technologies: [], url: '' })}
        renderItem={(project, update) => (
          <>
            <TextInput label="Name" value={project.name} onChange={(name) => update({ ...project, name })} />
            <TextInput
              label="Company (leave empty for a personal project)"
              value={project.organization ?? ''}
              onChange={(organization) => update({ ...project, organization })}
            />
            <TextInput label="Link (optional)" value={project.url} onChange={(url) => update({ ...project, url })} />
            <TextArea
              label="Description"
              rows={3}
              value={project.description}
              onChange={(description) => update({ ...project, description })}
            />
            <ListTextArea
              label="Technologies (comma-separated)"
              separator="commas"
              rows={1}
              initialValue={project.technologies}
              onChange={(technologies) => update({ ...project, technologies })}
            />
          </>
        )}
      />

      <ListTextArea
        label="Achievements: awards, talks, open source and similar (one per line)"
        initialValue={profile.achievements}
        onChange={(achievements) => setProfile({ ...profile, achievements })}
      />

      <ListTextArea
        label="Certifications (one per line)"
        initialValue={profile.certifications}
        onChange={(certifications) => setProfile({ ...profile, certifications })}
      />

      <Repeatable
        title="Languages"
        items={profile.languages}
        onChange={(languages) => setProfile({ ...profile, languages })}
        createItem={() => ({ language: '', level: '' })}
        renderItem={(entry, update) => (
          <div className="grid gap-2 sm:grid-cols-2">
            <TextInput label="Language" value={entry.language} onChange={(language) => update({ ...entry, language })} />
            <TextInput
              label="Level (such as Native or Fluent)"
              value={entry.level}
              onChange={(level) => update({ ...entry, level })}
            />
          </div>
        )}
      />

      <TextArea
        label="Other facts: anything true about you that fits nowhere else. Tailored resumes may use it."
        value={profile.otherFacts}
        onChange={(otherFacts) => setProfile({ ...profile, otherFacts })}
      />

      <div className="flex items-center gap-3">
        <button className={primaryButton} disabled={save.isPending}>
          {save.isPending ? 'Saving…' : 'Save profile'}
        </button>
        {save.isSuccess && <span className="text-sm text-green-700">Saved</span>}
      </div>
      {save.isError && <ErrorText error={save.error} />}
    </form>
  )
}
