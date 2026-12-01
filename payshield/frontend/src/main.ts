import { bootstrapApplication } from '@angular/platform-browser';
import { App } from './app/app';
import { appConfig } from './app/app.config';

bootstrapApplication(App, appConfig).catch((error: unknown) => {
  // Fallo de arranque: se relanza para que lo capture el monitoreo, sin escribir en consola.
  throw error;
});
