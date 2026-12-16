import { useOutletContext, useParams } from "react-router-dom";
import type { Team } from "../api/client";

export type TeamContext = { team: Team; isManager: boolean; isOwner: boolean };

/** From the app shell: the phone drawer is opened in the header and shown by the team layout. */
export type ShellContext = { navOpen: boolean; closeNav: () => void };

export function useTeamContext(): TeamContext {
  return useOutletContext<TeamContext>();
}

export function useNumberParam(name: string): number {
  return Number(useParams()[name]);
}
