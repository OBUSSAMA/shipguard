import { ApplicationConfig } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter, withHashLocation } from '@angular/router';
import { routes } from './app.routes';
import { apiInterceptor } from './core';

// Hash routing (/#/shipments) means the .NET server needs no special URL rules for the Angular app.
export const appConfig: ApplicationConfig = {
  providers: [provideRouter(routes, withHashLocation()), provideHttpClient(withInterceptors([apiInterceptor]))],
};
