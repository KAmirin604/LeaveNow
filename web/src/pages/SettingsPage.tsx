import { AnswerBankSection } from './settings/AnswerBankSection'
import { PreferencesSection } from './settings/PreferencesSection'
import { SavedSearchesSection } from './settings/SavedSearchesSection'
import { SitesSection } from './settings/SitesSection'
import { TelegramSection } from './settings/TelegramSection'

export default function SettingsPage() {
  return (
    <div className="space-y-6">
      <PreferencesSection />
      <SavedSearchesSection />
      <SitesSection />
      <TelegramSection />
      <AnswerBankSection />
    </div>
  )
}
