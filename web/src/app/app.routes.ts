import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { adminGuard, Auth, authGuard, erBoardName, moduleGuard, profileGuard } from './core/auth';
import { DoctorsPage } from './features/doctors';
import { DashboardPage } from './features/dashboard';
import { ErBoardPage } from './features/er-board';
import { ErDoctorsPage } from './features/er-doctors';
import { ErJourneyPage } from './features/er-journey';
import { ErKpiPage } from './features/er-kpi';
import { JourneyPage } from './features/journey';
import { ManagementPage } from './features/management';
import { MissedPage } from './features/missed';
import { MissedDoctorsPage } from './features/missed-doctors';
import { OrBookPage } from './features/or-book';
import { PatientsPage } from './features/patients';
import { ProfilePage } from './features/profile';
import { Login } from './layout/login';
import { Shell } from './layout/shell';

export const routes: Routes = [
  { path: 'login', component: Login, title: 'Sign in · OR Tracker' },
  {
    path: '', component: Shell, canActivate: [authGuard], children: [
      { path: '', pathMatch: 'full', redirectTo: 'doctors' },
      // Admin/Director pages (every doctor): not for doctors.
      { path: 'doctors', component: DoctorsPage, canActivate: [adminGuard], title: 'Doctors · OR Tracker' },
      { path: 'dashboard', component: DashboardPage, canActivate: [moduleGuard('or')], title: 'Dashboard · OR Tracker' },
      { path: 'patients', component: PatientsPage, canActivate: [moduleGuard('or')], title: 'Patients · OR Tracker' },
      { path: 'journey', component: JourneyPage, canActivate: [moduleGuard('or')], title: 'Journey · OR Tracker' },
      { path: 'missed', component: MissedPage, canActivate: [moduleGuard('or')], title: 'Missed opportunities · OR Tracker' },
      { path: 'missed-doctors', component: MissedDoctorsPage, canActivate: [adminGuard], title: 'Missed Summary · OR Tracker' },
      { path: 'or-kpi-dashboard', component: ManagementPage, canActivate: [adminGuard], title: 'KPI Dashboard · OR Tracker' },
      { path: 'management', redirectTo: 'or-kpi-dashboard' }, // its address until December 2026
      { path: 'or-book', component: OrBookPage, canActivate: [adminGuard], title: 'OR Book · OR Tracker' },
      // Emergency: an ER doctor's own patients, or the whole department for an admin.
      { path: 'er-board', component: ErBoardPage, canActivate: [moduleGuard('er')], title: () => `${erBoardName(inject(Auth).user())} · OR Tracker` },
      { path: 'er-journey', component: ErJourneyPage, canActivate: [moduleGuard('er')], title: 'ER journey · OR Tracker' },
      { path: 'er-doctors', component: ErDoctorsPage, canActivate: [adminGuard], title: 'ER Summary · OR Tracker' },
      { path: 'er-kpi', component: ErKpiPage, canActivate: [adminGuard], title: 'ER Dashboard · OR Tracker' },
      { path: 'profile', component: ProfilePage, canActivate: [profileGuard], title: 'Profile · OR Tracker' },
      { path: 'doctor-or-book', component: OrBookPage, canActivate: [moduleGuard('or')], data: { scope: 'doctor' }, title: 'OR Book · OR Tracker' },
    ],
  },
  { path: '**', redirectTo: '' },
];
