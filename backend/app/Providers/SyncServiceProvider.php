<?php

namespace App\Providers;

use App\Sync\SyncRegistry;
use Illuminate\Support\ServiceProvider;

class SyncServiceProvider extends ServiceProvider
{
    public function register(): void
    {
        $this->app->singleton(SyncRegistry::class, function () {
            $registry = new SyncRegistry;

            // Los módulos de negocio registran aquí sus entidades, por ejemplo:
            // $registry->register('pagos', new \App\Sync\Handlers\PagoHandler);

            return $registry;
        });
    }
}
