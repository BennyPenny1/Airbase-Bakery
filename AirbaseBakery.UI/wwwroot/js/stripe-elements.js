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

    const stripe = Stripe(form.dataset.publishableKey);
    const elements = stripe.elements({
        clientSecret: form.dataset.clientSecret,
        appearance: {
            theme: 'stripe',
            variables: {
                colorPrimary: '#244c70',
                colorText: '#1e2b37',
                colorDanger: '#9e2933',
                borderRadius: '8px',
                fontFamily: 'system-ui, -apple-system, "Segoe UI", sans-serif'
            }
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