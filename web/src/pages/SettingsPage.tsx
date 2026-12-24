import { SectionNavigation } from '@/components/SectionNavigation'
import { AnswerBankSection } from './settings/AnswerBankSection'
import { DevCaptureSection } from './settings/DevCaptureSection'
import { PreferencesSection } from './settings/PreferencesSection'
import { SavedSearchesSection } from './settings/SavedSearchesSection'
import { SitesSection } from './settings/SitesSection'
import { TelegramSection } from './settings/TelegramSection'

const sections = [
  ['preferences', 'Job preferences', PreferencesSection],
  ['searches', 'Saved searches', SavedSearchesSection],
  ['sites', 'Job sites', SitesSection],
  ['telegram', 'Telegram', TelegramSection],
  ['answers', 'Answer bank', AnswerBankSection],
  ...(import.meta.env.DEV ? [['capture', 'Capture', DevCaptureSection] as const] : []),
] as const

const links = sections.map(([id, label]) => [id, label] as const)

export default function SettingsPage() {
  return (
    <div className="settings-page space-y-6 pb-6">
      <h1 className="text-3xl font-semibold tracking-tight">Settings</h1>
      <SectionNavigation label="Settings sections" sections={links} />
      {sections.map(([id, , Section]) => (
        <div key={id} id={id} tabIndex={-1} className="settings-section">
          <Section />
        </div>
      ))}
    </div>
  )
}
