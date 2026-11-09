<?php

namespace App\Mail;

use Illuminate\Bus\Queueable;
use Illuminate\Mail\Mailable;
use Illuminate\Mail\Mailables\Content;
use Illuminate\Mail\Mailables\Envelope;
use Illuminate\Queue\SerializesModels;

/** Correo con el PIN de una familia: con él y su correo entrará en la app móvil. */
class FamilyPinMail extends Mailable
{
    use Queueable, SerializesModels;

    public function __construct(
        public readonly string $familyName,
        public readonly string $pin,
        public readonly string $communityName,
        public readonly string $email,
    ) {}

    public function envelope(): Envelope
    {
        return new Envelope(subject: 'SINAGUA: el PIN de tu familia');
    }

    public function content(): Content
    {
        return new Content(view: 'mail.family-pin', text: 'mail.family-pin-text');
    }
}
