import { Routes } from '@angular/router';
import { adminGuard, authGuard, profileGuard } from './core/auth';
import { DoctorsPage } from './features/doctors';
import { DashboardPage } from './features/dashboard';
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
      { path: 'dashboard', component: DashboardPage, title: 'Dashboard · OR Tracker' },
      { path: 'patients', component: PatientsPage, title: 'Patients · OR Tracker' },
      { path: 'journey', component: JourneyPage, title: 'Journey · OR Tracker' },
      { path: 'missed', component: MissedPage, title: 'Missed opportunities · OR Tracker' },
      { path: 'missed-doctors', component: MissedDoctorsPage, canActivate: [adminGuard], title: 'Missed Summary · OR Tracker' },
      { path: 'management', component: ManagementPage, canActivate: [adminGuard], title: 'KPI Dashboard · OR Tracker' },
      { path: 'or-book', component: OrBookPage, canActivate: [adminGuard], title: 'OR Book · OR Tracker' },
      { path: 'profile', component: ProfilePage, canActivate: [profileGuard], title: 'Profile · OR Tracker' },
      { path: 'doctor-or-book', component: OrBookPage, data: { scope: 'doctor' }, title: 'OR Book · OR Tracker' },
    ],
  },
  { path: '**', redirectTo: '' },
];
