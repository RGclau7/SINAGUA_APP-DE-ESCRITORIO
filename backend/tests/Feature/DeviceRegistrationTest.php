<?php

namespace Tests\Feature;

use App\Models\AuditLog;
use App\Models\User;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Str;
use Laravel\Sanctum\Sanctum;
use Tests\TestCase;

class DeviceRegistrationTest extends TestCase
{
    use RefreshDatabase;

    public function test_devices_get_sequential_receipt_prefixes(): void
    {
        Sanctum::actingAs(User::factory()->create());

        $this->postJson('/api/v1/devices', ['id' => (string) Str::uuid(), 'name' => 'Caja 1'])
            ->assertCreated()
            ->assertJsonPath('data.receipt_prefix', 'E01')
            ->assertJsonPath('data.is_active', true);

        $this->postJson('/api/v1/devices', ['id' => (string) Str::uuid(), 'name' => 'Caja 2'])
            ->assertCreated()
            ->assertJsonPath('data.receipt_prefix', 'E02');

        $this->assertSame(2, AuditLog::where('action', 'device.registered')->count());
    }

    public function test_registration_is_idempotent(): void
    {
        Sanctum::actingAs(User::factory()->create());
        $id = (string) Str::uuid();

        $this->postJson('/api/v1/devices', ['id' => $id, 'name' => 'Caja 1'])->assertCreated();
        $this->postJson('/api/v1/devices', ['id' => $id, 'name' => 'Otro nombre'])
            ->assertOk()
            ->assertJsonPath('data.receipt_prefix', 'E01')
            ->assertJsonPath('data.name', 'Caja 1');
    }
}
