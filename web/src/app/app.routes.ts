import { Routes } from '@angular/router';
import { authGuard } from './core/guards/auth.guard';

/**
 * Application routing table for VitalQ Web.
 * Maps role-based routes for authentication, patient portal, doctor console, nurse station, and admin suite.
 */
export const routes: Routes = [
  // Default entry route redirects to Unified Login
  { path: '', redirectTo: 'login', pathMatch: 'full' },

  // Public Dual-Mode Authentication (Staff & Patient)
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login/login.component').then(m => m.LoginComponent)
  },

  // Public Walk-In Token Tracker (Anonymous Paper Slip Tracking)
  {
    path: 'track',
    loadComponent: () => import('./features/patient/public-tracker/public-tracker.component').then(m => m.PublicTrackerComponent)
  },

  // Patient OPD Portal (Dedicated Pages Architecture)
  {
    path: 'patient',
    loadComponent: () => import('./features/patient/patient-layout/patient-layout.component').then(m => m.PatientLayoutComponent),
    canActivate: [authGuard(['Patient', 'Admin'])],
    children: [
      {
        path: '',
        loadComponent: () => import('./features/patient/patient-dashboard/patient-dashboard.component').then(m => m.PatientDashboardComponent)
      },
      {
        path: 'book',
        loadComponent: () => import('./features/patient/patient-book/patient-book.component').then(m => m.PatientBookComponent)
      },
      {
        path: 'family',
        loadComponent: () => import('./features/patient/patient-family/patient-family.component').then(m => m.PatientFamilyComponent)
      },
      {
        path: 'history',
        loadComponent: () => import('./features/patient/patient-history/patient-history.component').then(m => m.PatientHistoryComponent)
      }
    ]
  },

  // Doctor Consultation & Queue Console (Clean Single URL: /doctor)
  {
    path: 'doctor',
    loadComponent: () => import('./features/doctor/doctor-dashboard/doctor-dashboard.component').then(m => m.DoctorDashboardComponent),
    canActivate: [authGuard(['Doctor', 'Admin'])]
  },

  // Nurse Clinical Vitals & Triage Station (Clean Single URL: /nurse)
  {
    path: 'nurse',
    loadComponent: () => import('./features/nurse/nurse-dashboard/nurse-dashboard.component').then(m => m.NurseDashboardComponent),
    canActivate: [authGuard(['Nurse', 'Admin'])]
  },

  // Hospital Administration Management Suite (Multi-Page Sidebar Layout)
  {
    path: 'admin',
    loadComponent: () => import('./features/admin/admin-layout/admin-layout.component').then(m => m.AdminLayoutComponent),
    canActivate: [authGuard(['Admin'])],
    children: [
      { path: '', redirectTo: 'dashboard', pathMatch: 'full' },
      {
        path: 'dashboard',
        loadComponent: () => import('./features/admin/dashboard/dashboard.component').then(m => m.DashboardComponent)
      },
      {
        path: 'doctors',
        loadComponent: () => import('./features/admin/doctors/doctors.component').then(m => m.DoctorsComponent)
      },
      {
        path: 'staff',
        loadComponent: () => import('./features/admin/staff/staff.component').then(m => m.StaffComponent)
      },
      {
        path: 'departments',
        loadComponent: () => import('./features/admin/departments/departments.component').then(m => m.DepartmentsComponent)
      },
      {
        path: 'nursing-stations',
        loadComponent: () => import('./features/admin/nursing-stations/nursing-stations.component').then(m => m.NursingStationsComponent)
      },
      {
        path: 'patients',
        loadComponent: () => import('./features/admin/patients/patients.component').then(m => m.PatientsComponent)
      }
    ]
  },

  // Access Denied (403)
  {
    path: 'unauthorized',
    loadComponent: () => import('./shared/pages/error-page/error-page.component').then(m => m.ErrorPageComponent),
    data: {
      statusCode: '403',
      title: 'Access Denied',
      message: 'You do not have permission to open this clinical section. Please return to your assigned portal.',
      showTrackLink: false
    }
  },

  // Wildcard fallback: Dedicated 404 Page Not Found
  {
    path: '**',
    loadComponent: () => import('./shared/pages/error-page/error-page.component').then(m => m.ErrorPageComponent),
    data: {
      statusCode: '404',
      title: 'Page Not Found',
      message: 'The page or clinic link you entered does not exist or may have moved.',
      showTrackLink: true
    }
  }
];
