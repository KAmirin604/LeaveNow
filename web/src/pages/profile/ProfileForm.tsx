import { useMutation } from '@tanstack/react-query'
import { ErrorText, ListTextArea, TextArea, TextInput } from '@/components/form'
import { inputClass } from '@/components/styles'
import { Repeatable } from '@/components/Repeatable'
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

function ProfileEntries({
  title,
  items,
  onChange,
}: {
  title: string
  items: string[]
  onChange: (items: string[]) => void
}) {
  return (
    <div className="space-y-2">
      <h3 className="text-sm font-medium text-slate-700">{title}</h3>
      <Repeatable<string>
        inline
        title={title}
        items={items}
        onChange={onChange}
        createItem={() => ''}
        rowClassName="grid grid-cols-[minmax(0,1fr)_2.5rem] items-end gap-2"
        renderItem={(value, update, index) => (
          <textarea
            aria-label={`${title} ${index + 1}`}
            rows={1}
            className={`${inputClass} field-sizing-content min-h-10`}
            value={value}
            onChange={(e) => update(e.target.value)}
          />
        )}
      />
    </div>
  )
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
      className="profile-form space-y-6"
      onSubmit={(e) => {
        e.preventDefault()
        save.mutate({
          ...profile,
          skills: profile.skills.filter(hasContent),
          roles: profile.roles.filter(hasContent),
          education: profile.education.filter(hasContent),
          projects: profile.projects.filter(hasContent),
          achievements: profile.achievements.map((value) => value.trim()).filter(Boolean),
          certifications: profile.certifications.map((value) => value.trim()).filter(Boolean),
          languages: profile.languages.filter(hasContent),
        })
      }}
    >
      <fieldset id="contact" tabIndex={-1} className="profile-section grid gap-5 sm:grid-cols-2 sm:gap-x-6 sm:[&>label:nth-last-child(-n+2)]:col-span-2">
        <legend>Contact</legend>
        <TextInput label="Full name" value={profile.contact.fullName} onChange={(v) => setContact('fullName', v)} />
        <TextInput label="Email" type="email" value={profile.contact.email} onChange={(v) => setContact('email', v)} />
        <TextInput label="Phone" value={profile.contact.phone} onChange={(v) => setContact('phone', v)} />
        <TextInput label="Location" value={profile.contact.location} onChange={(v) => setContact('location', v)} />
        <TextInput
          label="LinkedIn URL"
          value={profile.contact.linkedInUrl}
          onChange={(v) => setContact('linkedInUrl', v)}
        />
        <TextInput
          label="GitHub URL"
          value={profile.contact.gitHubUrl ?? ''}
          onChange={(v) => setContact('gitHubUrl', v)}
        />
        <TextArea label="Summary" value={profile.summary} onChange={(summary) => setProfile({ ...profile, summary })} />
      </fieldset>

      <SkillsEditor skills={profile.skills} onChange={(skills) => setProfile({ ...profile, skills })} />

      <Repeatable
        title="Experience"
        items={profile.roles}
        onChange={(roles) => setProfile({ ...profile, roles })}
        createItem={() => ({ title: '', company: '', location: '', startDate: '', endDate: '', bullets: [] })}
        renderItem={(role, update) => (
          <>
            <div className="grid items-end gap-4 sm:grid-cols-2 sm:gap-x-6">
              <TextInput label="Title" value={role.title} onChange={(title) => update({ ...role, title })} />
              <TextInput label="Company" value={role.company} onChange={(company) => update({ ...role, company })} />
              <TextInput label="Location" value={role.location} onChange={(location) => update({ ...role, location })} />
              <div className="grid grid-cols-2 items-end gap-3">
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
        createItem={() => ({ institution: '', qualification: '', cgpa: '', startDate: '', endDate: '', details: '' })}
        renderItem={(entry, update) => (
          <div className="grid items-end gap-4 sm:grid-cols-2 sm:gap-x-6">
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
            <TextInput label="CGPA (optional)" value={entry.cgpa ?? ''} onChange={(cgpa) => update({ ...entry, cgpa })} />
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

      <fieldset id="achievements" tabIndex={-1} className="profile-section space-y-5">
        <legend>Achievements and certifications</legend>
        <ProfileEntries
          title="Achievements"
          items={profile.achievements}
          onChange={(achievements) => setProfile({ ...profile, achievements })}
        />
        <ProfileEntries
          title="Certifications"
          items={profile.certifications}
          onChange={(certifications) => setProfile({ ...profile, certifications })}
        />
      </fieldset>

      <Repeatable
        title="Languages"
        rowClassName="profile-entry grid items-end gap-3 sm:grid-cols-[1fr_2.5rem]"
        items={profile.languages}
        onChange={(languages) => setProfile({ ...profile, languages })}
        createItem={() => ({ language: '', level: '' })}
        renderItem={(entry, update) => (
          <div className="grid items-end gap-4 sm:grid-cols-2 sm:gap-x-6">
            <TextInput label="Language" value={entry.language} onChange={(language) => update({ ...entry, language })} />
            <TextInput
              label="Level (such as Native or Fluent)"
              value={entry.level}
              onChange={(level) => update({ ...entry, level })}
            />
          </div>
        )}
      />

      <fieldset id="other" tabIndex={-1} className="profile-section">
        <legend>Other facts</legend>
        <TextArea
          label="Additional details for tailored resumes"
          value={profile.otherFacts}
          onChange={(otherFacts) => setProfile({ ...profile, otherFacts })}
        />
      </fieldset>

      <div className="flex items-center gap-4 pb-6">
        <button className="cursor-pointer rounded-lg bg-slate-900 px-6 py-2.5 text-sm font-semibold text-white hover:bg-slate-700 disabled:opacity-50" disabled={save.isPending}>
          {save.isPending ? 'Saving…' : 'Save profile'}
        </button>
        {save.isSuccess && <span role="status" className="text-sm font-medium text-emerald-700">Saved</span>}
      </div>
      {save.isError && <ErrorText error={save.error} />}
    </form>
  )
}
