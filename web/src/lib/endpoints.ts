import { api, ApiError } from './api'
import type {
  AnswerBankEntry,
  AnswerInput,
  DiscoveryStatus,
  Health,
  JobDetail,
  JobListItem,
  JobPreferences,
  JobSource,
  JobStatus,
  ProfileData,
  ProfileResponse,
  QuestionItem,
  SavedSearch,
  SavedSearchInput,
  SiteState,
  TelegramStatus,
} from './types'

export const getHealth = () => api.get<Health>('/api/health')

export async function getProfile(): Promise<ProfileResponse | null> {
  try {
    return await api.get<ProfileResponse>('/api/profile')
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) return null
    throw error
  }
}
export const clearProfile = () => api.send<void>('DELETE', '/api/profile')
export const saveProfile = (data: ProfileData) => api.send<ProfileResponse>('PUT', '/api/profile', data)
export const uploadResume = (file: File) => api.upload<ProfileResponse>('/api/profile/resume', file)

export const getPreferences = () => api.get<JobPreferences>('/api/preferences')
export const savePreferences = (preferences: JobPreferences) =>
  api.send<JobPreferences>('PUT', '/api/preferences', preferences)

export const getSearches = () => api.get<SavedSearch[]>('/api/searches')
export const createSearch = (input: SavedSearchInput) => api.send<SavedSearch>('POST', '/api/searches', input)
export const updateSearch = (id: number, input: SavedSearchInput) =>
  api.send<SavedSearch>('PUT', `/api/searches/${id}`, input)
export const deleteSearch = (id: number) => api.send<void>('DELETE', `/api/searches/${id}`)

export const getAnswers = () => api.get<AnswerBankEntry[]>('/api/answers')
export const createAnswer = (input: AnswerInput) => api.send<AnswerBankEntry>('POST', '/api/answers', input)
export const updateAnswer = (id: number, input: AnswerInput) =>
  api.send<AnswerBankEntry>('PUT', `/api/answers/${id}`, input)
export const deleteAnswer = (id: number) => api.send<void>('DELETE', `/api/answers/${id}`)

export const getJobs = (status: JobStatus | '') =>
  api.get<JobListItem[]>(status ? `/api/jobs?status=${status}` : '/api/jobs')

export const getJob = (id: number) => api.get<JobDetail>(`/api/jobs/${id}`)
export const approveJob = (id: number) => api.send<JobListItem>('POST', `/api/jobs/${id}/approve`)
export const resumeUrl = (id: number) => `/api/jobs/${id}/resume`

export const getDiscovery = () => api.get<DiscoveryStatus>('/api/discovery')
export const scanNow = () => api.send<void>('POST', '/api/discovery/scan')
export const resumeScans = () => api.send<DiscoveryStatus>('POST', '/api/discovery/resume')

export const getSites = () => api.get<SiteState[]>('/api/sites')
export const resumeSite = (site: JobSource) => api.send<SiteState>('POST', `/api/sites/${site}/resume`)
export const openLoginWindow = (site: JobSource) => api.send<void>('POST', `/api/sites/${site}/login`)

export const getTelegram = () => api.get<TelegramStatus>('/api/telegram')

export const setDryRun = (site: JobSource, dryRunOnly: boolean) =>
  api.send<SiteState>('PUT', `/api/sites/${site}/dry-run`, { dryRunOnly })

export const getQuestions = () => api.get<QuestionItem[]>('/api/questions')
export const answerQuestion = (id: number, answer: string) =>
  api.send<{ id: number; answer: string }>('POST', `/api/questions/${id}/answer`, { answer })

export const openJobPageForCapture = (site: JobSource, url: string) =>
  api.send<void>('POST', '/api/dev/captures/walk', { site, url })
export const captureCurrentStep = () => api.send<{ file: string }>('POST', '/api/dev/captures/current')

