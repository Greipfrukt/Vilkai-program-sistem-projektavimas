import type { ReactNode } from "react";
import { Navigate, Outlet, Route, Routes, useLocation } from "react-router-dom";
import { useAuth } from "./hooks/auth";
import { CheckEmailPage, LoginPage, RegisterPage, VerifyEmailPage } from "./pages/AuthPages";
import CalendarPage from "./pages/CalendarPage";
import ChannelPage from "./pages/ChannelPage";
import ProfilePage from "./pages/ProfilePage";
import TaskBoardPage from "./pages/TaskBoardPage";
import TeamLayout, { TeamHome } from "./pages/TeamLayout";
import TeamSettingsPage from "./pages/TeamSettingsPage";
import TeamsPage from "./pages/TeamsPage";
import AppShell from "./components/AppShell";
import { ContentPanel, ErrorPage, Hint } from "./components/ui";

function RequireAuth({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth();
  const location = useLocation();
  if (!ready) return <Hint className="page" />;
  if (!user) return <Navigate to="/login" state={{ from: location.pathname }} replace />;
  return <>{children}</>;
}

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/register" element={<RegisterPage />} />
      <Route path="/check-email" element={<CheckEmailPage />} />
      <Route path="/verify-email" element={<VerifyEmailPage />} />
      <Route
        element={
          <RequireAuth>
            <AppShell />
          </RequireAuth>
        }
      >
        <Route element={<ContentPanel><Outlet /></ContentPanel>}>
          <Route index element={<TeamsPage />} />
          <Route path="profile" element={<ProfilePage />} />
          <Route path="calendar" element={<CalendarPage />} />
          <Route path="*" element={<ErrorPage kind="not-found" />} />
        </Route>
        <Route path="teams/:teamId" element={<TeamLayout />}>
          <Route index element={<TeamHome />} />
          <Route path="channels/:channelId" element={<ChannelPage />} />
          <Route path="tasks" element={<TaskBoardPage />} />
          <Route path="settings" element={<TeamSettingsPage />} />
          <Route path="*" element={<ErrorPage kind="not-found" />} />
        </Route>
      </Route>
    </Routes>
  );
}
