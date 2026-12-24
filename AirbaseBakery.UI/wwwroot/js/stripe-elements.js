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

    const colorPrimary = readToken('--color-6');
    const colorBackground = readToken('--color-1');
    const colorText = readToken('--color-2');
    const colorDanger = readToken('--color-12');
    const fontFamily = readToken('--font-2') || 'system-ui, -apple-system, sans-serif';
    const borderRadius = readToken('--radius-sm') || '10px';

    const variables = {
        borderRadius,
        fontFamily
    };
    if (colorPrimary) variables.colorPrimary = colorPrimary;
    if (colorBackground) variables.colorBackground = colorBackground;
    if (colorText) variables.colorText = colorText;
    if (colorDanger) variables.colorDanger = colorDanger;

    const rules = {};
    if (colorText) {
        rules['.Input'] = {
            border: `2px solid ${colorText}`,
            boxShadow: 'none'
        };
        rules['.Input:focus'] = {
            border: `2px solid ${colorText}`,
            boxShadow: colorPrimary ? `0 0 0 3px ${colorPrimary}` : 'none'
        };
        rules['.Label'] = {
            color: colorText,
            fontWeight: '700'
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

    form.addEventListener('submit', async event => {
        event.preventDefault();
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

        if (error) {
            showMessage(error.message || 'Your payment could not be completed. Please try again.');
            submitButton.disabled = false;
            return;
        }

        window.location.assign(form.dataset.returnUrl);
    });
})();
