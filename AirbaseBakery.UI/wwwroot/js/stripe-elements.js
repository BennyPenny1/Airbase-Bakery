(() => {
    const form = document.getElementById('checkout-form');
    const paymentElementContainer = document.getElementById('payment-element');
    const submitButton = document.getElementById('submit-payment');
    const message = document.getElementById('payment-message');

    if (!form || !paymentElementContainer || !submitButton || !message) {
        return;
    }

    const showMessage = text => {
        message.textContent = text;
        message.classList.remove('d-none');
    };

    if (typeof Stripe !== 'function' || !form.dataset.publishableKey || !form.dataset.clientSecret) {
        showMessage('Secure payment could not be loaded. Please refresh the page or try again later.');
        return;
    }

    const rootStyles = getComputedStyle(document.documentElement);
    const readToken = name => rootStyles.getPropertyValue(name).trim();

    const colorPrimary = readToken('--color-primary');
    const colorSurface = readToken('--color-surface');
    const colorSecondary = readToken('--color-secondary');
    const colorDanger = readToken('--color-error');
    const fontFamily = readToken('--font-2') || 'system-ui, -apple-system, sans-serif';

    const variables = {
        borderRadius: '0px',
        fontFamily
    };
    if (colorPrimary) {
        variables.colorPrimary = colorPrimary;
        variables.colorText = colorPrimary;
    }
    if (colorSurface) variables.colorBackground = colorSurface;
    if (colorDanger) variables.colorDanger = colorDanger;

    const rules = {};
    if (colorPrimary) {
        rules['.Input'] = {
            border: `1.5px solid ${colorPrimary}`,
            borderRadius: '0px',
            boxShadow: 'none'
        };
        rules['.Input:focus'] = {
            border: `1.5px solid ${colorSecondary || colorPrimary}`,
            boxShadow: 'none'
        };
        rules['.Label'] = {
            color: colorPrimary,
            fontWeight: '600',
            textTransform: 'uppercase',
            letterSpacing: '0.06em',
            fontSize: '0.78rem'
        };
    }

    const stripe = Stripe(form.dataset.publishableKey);
    const elements = stripe.elements({
        clientSecret: form.dataset.clientSecret,
        appearance: {
            theme: 'stripe',
            variables,
            rules
        }
    });
    const paymentElement = elements.create('payment', {
        defaultValues: {
            billingDetails: {
                email: form.dataset.customerEmail || undefined
            }
        }
    });
    paymentElement.mount(paymentElementContainer);
    paymentElement.on('ready', () => {
        submitButton.disabled = false;
    });
    paymentElement.on('loaderror', () => {
        showMessage('The card form could not load. Check your connection, then refresh this page.');
    });

    form.addEventListener('submit', async event => {
        event.preventDefault();
        window.formNotSentYet(form); // the button is switched off instead
        submitButton.disabled = true;
        message.classList.add('d-none');

        const {error: submitError} = await elements.submit();
        if (submitError) {
            showMessage(submitError.message || 'Check your payment details and try again.');
            submitButton.disabled = false;
            return;
        }

        const {error} = await stripe.confirmPayment({
            elements,
            confirmParams: {return_url: form.dataset.returnUrl},
            redirect: 'if_required'
        });

        if (error && error.payment_intent && error.payment_intent.status === 'canceled') {
            window.location.assign(form.dataset.returnUrl); // the hold ran out: that page explains and links to the cart
            return;
        }

        if (error) {
            showMessage(error.message || 'Your payment could not be completed. Please try again.');
            submitButton.disabled = false;
            return;
        }

        window.location.assign(form.dataset.returnUrl);
    });
})();
