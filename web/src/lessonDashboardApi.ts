import { call } from './api'

export type ContinueLesson = { id: number; title: string; level: number; paragraph: number; progress: number; imageUrl: string | null }
export type LessonDashboard = {
  today: string; newLessonCount: number; continueLesson: ContinueLesson | null
  dueFlashcards: number; mistakes: number; weeklyReadLessons: number; weeklyStudyDays: number
  weeklyQuestions: number; weeklyAccuracy: number | null
}
export const fetchLessonDashboard = (signal?: AbortSignal) => call<LessonDashboard>('GET', '/api/me/lessons/dashboard', { signal })
export const saveReadingPosition = (id: number, level: number, paragraph: number) =>
  call<void>('PUT', `/api/me/lessons/${id}/reading-position`, { body: { level, paragraph } })
