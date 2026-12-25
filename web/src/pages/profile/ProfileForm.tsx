import { useId, useRef } from 'react'
import { hashKey, useIsMutating, useMutation } from '@tanstack/react-query'
import { ErrorText, ListTextArea, TextArea, TextInput, TextSuggestions } from '@/components/form'
import { Repeatable } from '@/components/Repeatable'
import { saveProfile } from '@/lib/endpoints'
import { SkillsEditor } from './SkillsEditor'
import { SummaryEditor } from './RichText'
import { plain } from './richTextDom'
import { BulletEditor } from './BulletEditor'
import { cleanDescription, bulletGroups } from './projectPoints'
import type { ContactInfo, ProfileData, ProfileResponse } from '@/lib/types'

function hasContent(row: object) {
  return Object.values(row).some((value) => {
    if (Array.isArray(value)) return value.length > 0
    if (typeof value === 'string') return value.trim() !== ''
    return value != null
  })
}

function cleanGroups(groups: string[]) {
  return groups
    .map((group) => group.split('\n').map((line) => line.trim()).filter(Boolean).join('\n'))
    .filter(Boolean)
}

function prepareProfile(profile: ProfileData) {
  return {
    ...profile,
    skills: profile.skills.filter(hasContent),
    roles: profile.roles
      .map((role) => ({ ...role, bullets: cleanGroups(role.bullets) }))
      .filter(hasContent),
    education: profile.education.filter(hasContent),
    projects: profile.projects
      .map((project) => ({ ...project, description: cleanDescription(project.description) }))
      .filter(hasContent),
    achievements: cleanGroups(profile.achievements).filter((line) => plain(line).trim() !== '##'),
    activities: cleanGroups(profile.activities ?? []),
    certifications: cleanGroups(profile.certifications),
    languages: profile.languages.filter(hasContent),
  }
}

export function ProfileForm({
  profile,
  saved,
  setProfile,
  onSaved,
}: {
  profile: ProfileData
  saved: ProfileData
  setProfile: (data: ProfileData) => void
  onSaved: (profile: ProfileResponse) => void
}) {
  const uploading = useIsMutating({ mutationKey: ['profile', 'upload'] }) > 0
  const subheadingList = useId()
  const pending = useRef<ProfileData | null>(null)
  const save = useMutation({
    mutationKey: ['profile', 'save'],
    scope: { id: 'profile-write' },
    mutationFn: saveProfile,
    onSuccess: onSaved,
    onSettled: (_, __, submitted) => {
      if (pending.current === submitted) pending.current = null
    },
  })
  const data = prepareProfile(profile)
  const signature = hashKey([data])
  const changed = signature !== hashKey([prepareProfile(saved)])
  const missingTitle = profile.certifications.findIndex((entry) =>
    !plain(entry.split('\n')[0]).trim() && plain(entry).trim())
  const incomplete = !data.contact.fullName.trim() || missingTitle >= 0 ||
    data.skills.some((skill) => !skill.name.trim()) ||
    data.roles.some((role) => !role.title.trim() || !role.company.trim()) ||
    data.languages.some((entry) => !entry.language.trim())

  function persist(form: HTMLFormElement, manual = false) {
    if (uploading) return
    if (!manual && (incomplete || !form.checkValidity())) return
    // Compare with the last queued write too: a user can undo an edit while it is saving.
    if (pending.current ? hashKey([pending.current]) === signature : !changed && !manual) return
    pending.current = data
    save.mutate(data)
  }

  const setContact = (field: keyof ContactInfo, value: string) =>
    setProfile({ ...profile, contact: { ...profile.contact, [field]: value } })

  return (
    <form
      className="profile-form space-y-6 [&_input]:scroll-mb-24 [&_textarea]:scroll-mb-24 [&_select]:scroll-mb-24 [&_.rich-line]:scroll-mb-24"
      inert={uploading}
      onBlur={(e) => {
        if (!e.target.matches('input, textarea, select, [contenteditable]')) return
        if (e.relatedTarget instanceof Element && e.relatedTarget.closest('[data-profile-action]')) return
        persist(e.currentTarget)
      }}
      onSubmit={(e) => {
        e.preventDefault()
        if (missingTitle >= 0) {
          const index = profile.certifications.slice(0, missingTitle).join('\n').split('\n').length
          const number = missingTitle === 0 ? 1 : index + 1
          e.currentTarget.querySelector<HTMLElement>(`[aria-label="Certifications ${number}"]`)?.focus()
          window.alert('Enter a certificate name above its courses before saving.')
          return
        }
        persist(e.currentTarget, true)
      }}
    >
      <fieldset id="contact" tabIndex={-1} className="profile-section grid gap-5 sm:grid-cols-2 sm:gap-x-6">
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
        <SummaryEditor value={profile.summary} onChange={(summary) => setProfile({ ...profile, summary })} />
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
            <BulletEditor
              label="Bullets"
              value={role.bullets.join('\n• ')}
              onChange={(value) => update({ ...role, bullets: bulletGroups(value) })}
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

      <TextSuggestions id={subheadingList} values={profile.projects.map((project) => project.subheading)} />
      <Repeatable
        title="Projects"
        items={profile.projects}
        onChange={(projects) => setProfile({ ...profile, projects })}
        createItem={() => ({ name: '', organization: '', description: '', technologies: [], url: '' })}
        renderItem={(project, update) => (
          <>
            <TextInput
              label="Subheading (optional)"
              list={subheadingList}
              value={project.subheading ?? ''}
              onChange={(subheading) => update({ ...project, subheading })}
            />
            <TextInput label="Name" value={project.name} onChange={(name) => update({ ...project, name })} />
            <TextInput
              label="Company (leave empty for a personal project)"
              value={project.organization ?? ''}
              onChange={(organization) => update({ ...project, organization })}
            />
            <TextInput label="Link (optional)" value={project.url} onChange={(url) => update({ ...project, url })} />
            <BulletEditor
              label="Description"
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
        <BulletEditor
          label="Achievements"
          allowHeadings
          value={profile.achievements.join('\n• ')}
          onChange={(value) => setProfile({ ...profile, achievements: bulletGroups(value) })}
        />
        <BulletEditor
          label="Certifications"
          certificateMode
          value={profile.certifications.join('\n• ')}
          onChange={(value) => setProfile({ ...profile, certifications: bulletGroups(value) })}
        />
      </fieldset>

      <fieldset id="activities" tabIndex={-1} className="profile-section">
        <legend>Competitions &amp; Professional Activities</legend>
        <BulletEditor
          label="Activities"
          value={(profile.activities ?? []).join('\n• ')}
          onChange={(value) => setProfile({ ...profile, activities: bulletGroups(value) })}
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

      <div className="sticky bottom-0 z-10 flex flex-wrap items-center gap-3 border-t border-slate-200 bg-slate-50/95 py-3 backdrop-blur">
        <button data-profile-action="" className="cursor-pointer rounded-lg bg-slate-900 px-6 py-2.5 text-sm font-semibold text-white hover:bg-slate-700 disabled:opacity-50" disabled={save.isPending}>
          {save.isPending ? 'Saving…' : 'Save profile'}
        </button>
        <span role="status" className="text-sm font-medium text-slate-600">
          {save.isPending ? 'Saving…' : save.isError ? 'Not saved' : changed ? 'Unsaved changes' : save.isSuccess ? 'Saved' : ''}
        </span>
        {save.isError && <ErrorText error={save.error} />}
      </div>
    </form>
  )
}
