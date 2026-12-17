import { createPluginHostClient } from "@wonderland/plugin-ui-sdk";
export type Session = {
  session: string;
  levelPath: string;
  revision: string;
  mode: string;
  pid?: number;
};
export type BridgeReply<T = unknown> = {
  status: "ok";
  data: T;
  session?: string;
  revision?: string;
};
export type Environment = {
  version: string;
  home: string;
  editorReady: boolean;
  editorVersion?: string;
  dataReady: boolean;
  message?: string;
  gamePath?: string | null;
};
export const host = createPluginHostClient("wla_miliastra_sandbox");
