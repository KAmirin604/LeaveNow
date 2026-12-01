import { AnswerBankSection } from './settings/AnswerBankSection'
import { PreferencesSection } from './settings/PreferencesSection'
import { SavedSearchesSection } from './settings/SavedSearchesSection'
import { SitesSection } from './settings/SitesSection'

export default function SettingsPage() {
  return (
    <div className="space-y-6">
      <PreferencesSection />
      <SavedSearchesSection />
      <SitesSection />
      <AnswerBankSection />
    </div>
  )
}
