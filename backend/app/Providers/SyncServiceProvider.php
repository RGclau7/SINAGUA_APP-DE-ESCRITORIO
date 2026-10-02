<?php

namespace App\Providers;

use App\Sync\Handlers\UserSyncHandler;
use App\Sync\SyncRegistry;
use App\Users\UserChangePublisher;
use Illuminate\Support\ServiceProvider;

class SyncServiceProvider extends ServiceProvider
{
    public function register(): void
    {
        $this->app->singleton(SyncRegistry::class, function () {
            $registry = new SyncRegistry;

            // Cada módulo registra aquí sus entidades.
            $registry->register(UserChangePublisher::ENTITY, $this->app->make(UserSyncHandler::class));

            return $registry;
        });
    }
}
