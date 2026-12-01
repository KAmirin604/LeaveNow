import { api, ApiError } from './api'
import type {
  AnswerBankEntry,
  AnswerInput,
  Health,
  JobPreferences,
  ProfileData,
  ProfileResponse,
  SavedSearch,
  SavedSearchInput,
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
