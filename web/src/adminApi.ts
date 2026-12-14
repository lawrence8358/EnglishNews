import { call } from './api'

// 系統管理員（首次設定、登入、管理成員）的 API，對應 src/EnglishNews.Web/Api/AdminEndpoints.cs

export type AdminStatus = {
  /** 系統裡還沒有管理員，需要先做首次設定。 */
  setupRequired: boolean
  /** 這個瀏覽器目前是否以管理員登入。 */
  signedIn: boolean
  username: string | null
}

export type AdminMember = { id: number; name: string; createdAt: string; avatarIndex: number }

export const fetchAdminStatus = (signal?: AbortSignal) =>
  call<AdminStatus>('GET', '/api/admin/status', { signal, handleUnauthorized: false })

export const setupAdmin = (username: string, password: string) =>
  call<AdminStatus>('POST', '/api/admin/setup', { body: { username, password } })

export const adminSignIn = (username: string, password: string) =>
  call<AdminStatus>('POST', '/api/admin/session', { body: { username, password }, handleUnauthorized: false })

export const adminSignOut = () => call<void>('DELETE', '/api/admin/session')

export const changeAdminPassword = (oldPassword: string, newPassword: string) =>
  call<void>('POST', '/api/admin/password', { body: { oldPassword, newPassword } })

export const listAdminMembers = (signal?: AbortSignal) => call<AdminMember[]>('GET', '/api/admin/members', { signal })

export const resetMemberPin = (memberId: number, pin: string) =>
  call<void>('POST', `/api/admin/members/${memberId}/pin`, { body: { pin } })

export const deleteMemberAsAdmin = (memberId: number) => call<void>('DELETE', `/api/admin/members/${memberId}`)
