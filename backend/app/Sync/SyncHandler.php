<?php

namespace App\Sync;

/**
 * Cada entidad sincronizable (pagos, viviendas, ...) registra un handler.
 * Los módulos M4 en adelante agregan los suyos en SyncServiceProvider.
 */
interface SyncHandler
{
    public function policy(): SyncPolicy;

    /**
     * Aplica la mutación dentro de la transacción y devuelve el estado canónico
     * del registro que se publicará en el feed de cambios (null si se eliminó).
     *
     * @throws SyncRejected
     */
    public function apply(Mutation $mutation): ?array;
}
