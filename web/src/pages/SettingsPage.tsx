import { AnswerBankSection } from './settings/AnswerBankSection'
import { PreferencesSection } from './settings/PreferencesSection'
import { SavedSearchesSection } from './settings/SavedSearchesSection'

export default function SettingsPage() {
  return (
    <div className="space-y-6">
      <PreferencesSection />
      <SavedSearchesSection />
      <AnswerBankSection />
    </div>
  )
}
