export type ContactInfo = { fullName: string; email: string; phone: string; location: string; linkedInUrl: string; gitHubUrl: string }

export type WorkRole = {
  title: string
  company: string
  location: string
  startDate: string
  endDate: string
  bullets: string[]
}

export type EducationEntry = {
  institution: string
  qualification: string
  cgpa?: string
  startDate: string
  endDate: string
  details: string
}

export type ProjectEntry = { subheading?: string; name: string; organization: string; description: string; technologies: string[]; url: string }

export const skillLevels = ['Familiar', 'Working', 'Strong', 'Expert'] as const

export type SkillLevel = (typeof skillLevels)[number]

export type Skill = { name: string; years: number | null; level: SkillLevel | null; group: string }

export type LanguageEntry = { language: string; level: string }

export type ProfileData = {
  contact: ContactInfo
  summary: string
  skills: Skill[]
  roles: WorkRole[]
  education: EducationEntry[]
  projects: ProjectEntry[]
  certifications: string[]
  achievements: string[]
  activities: string[]
  languages: LanguageEntry[]
  otherFacts: string
}

export type ProfileResponse = { data: ProfileData; hasResume: boolean; updatedAt: string; added: string[] }

export type JobPreferences = {
  id: number
  excludedCompanies: string[]
  bannedKeywords: string[]
  salaryCurrency: string
  minMonthlySalary: number | null
  expectedMonthlySalary: number | null
  expectedMonthlySalarySgd: number | null
  maxYearsRequired: number | null
  allowOnSite: boolean
  allowHybrid: boolean
  allowRemote: boolean
  noticePeriod: string
}

export type SavedSearch = {
  id: number
  keywords: string
  location: string
  includeLinkedIn: boolean
  includeJobStreet: boolean
  enabled: boolean
  createdAt: string
}

export type SavedSearchInput = Omit<SavedSearch, 'id' | 'createdAt'>

export type AnswerBankEntry = {
  id: number
  question: string
  normalizedQuestion: string
  answer: string
  source: 'Settings' | 'Telegram'
  createdAt: string
  lastUsedAt: string | null
}

export type AnswerInput = { question: string; answer: string }

export type Health = { status: string; database: string }

export type JobSource = 'LinkedIn' | 'JobStreet'

export type JobStatus =
  | 'Discovered'
  | 'Rejected'
  | 'Screened'
  | 'BelowThreshold'
  | 'Scored'
  | 'Notified'
  | 'Declined'
  | 'Approved'
  | 'Tailored'
  | 'Applying'
  | 'Applied'
  | 'Failed'
  | 'NeedsManual'

export type JobListItem = {
  id: number
  source: JobSource
  title: string
  company: string
  location: string | null
  salaryText: string | null
  postedAt: string | null
  discoveredAt: string
  status: JobStatus
  rejectReason: string | null
  failReason: string | null
  url: string
  score: number | null
  applyLabel: string | null
}

export type DiscoveryStatus = {
  autoScan: boolean
  paused: boolean
  nextScanAt: string | null
  lastStartedAt: string | null
  lastFinishedAt: string | null
}

export type SitePauseReason = 'Captcha' | 'LoggedOut' | 'RepeatedFailures'

export type SiteState = {
  site: JobSource
  displayName: string
  isPaused: boolean
  pauseReason: SitePauseReason | null
  pausedUntil: string | null
  consecutiveFailures: number
  lastError: string | null
  lastScanAt: string | null
  dryRunOnly: boolean
  latestDryRuns: DryRunShot[]
}

export type ScoreBreakdown = { skills: number; seniority: number; domain: number; locationSalary: number }

export type FullScoreDetail = {
  total: number
  breakdown: ScoreBreakdown
  topMatches: string[]
  missingSkills: string[]
  model: string
  scoredAt: string
}

export type JobDetail = {
  job: JobListItem
  quickScore: number | null
  fullScore: FullScoreDetail | null
  attempts: AttemptItem[]
}

export type TelegramSetup = 'NotSetUp' | 'WaitingForStart' | 'Connected'

export type TelegramStatus = { setup: TelegramSetup; botName: string | null }

export type ApplyOutcome = 'Applied' | 'Failed' | 'NeedsManual' | 'NeedsAnswer' | 'DryRun' | 'Unconfirmed' | 'Cancelled'

export type AttemptItem = {
  id: number
  startedAt: string
  finishedAt: string | null
  outcome: ApplyOutcome | null
  dryRun: boolean
  error: string | null
  screenshotUrl: string | null
}

export type DryRunShot = {
  attemptId: number
  jobId: number
  jobTitle: string
  company: string
  finishedAt: string | null
  screenshotUrl: string
}

export type FieldKind = 'Text' | 'Number' | 'LongText' | 'Select' | 'Radio' | 'Checkbox' | 'MultiSelect' | 'File'

export type QuestionItem = {
  id: number
  jobId: number
  jobTitle: string
  company: string
  question: string
  kind: FieldKind
  options: string[]
  askedAt: string
}
