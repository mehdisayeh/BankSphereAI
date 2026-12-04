export type Conversation = {
  id: string; title: string; summary: string; revision: number
  createdAtUtc: string; lastActivityAtUtc: string; expiresAtUtc: string
}
export type Session = Omit<Conversation, "summary"> & { messages: { role: string; text: string }[] }
export type Answer = { answer: { answer: string; requiresHumanSupport: boolean }; revision: number }
export const sessions = "/api/ai/sessions"
export const sessionPath = (id: string) => sessions + "/" + encodeURIComponent(id)
