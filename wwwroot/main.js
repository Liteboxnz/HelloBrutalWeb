import { dotnet } from './_framework/dotnet.js'

const loader = document.getElementById('loader');
const status = document.getElementById('status');
const canvas = document.getElementById('canvas');
let loaderDismissed = false;

function setStatus(text) {
    status.textContent = text;
    if (loaderDismissed)
        loader.hidden = false;
    console.log(text);
}

function dismissLoader() {
    loaderDismissed = true;
    loader.hidden = true;
    canvas.focus();
}

function resizeCanvas() {
    const width = Math.max(1, Math.floor(canvas.clientWidth * devicePixelRatio));
    const height = Math.max(1, Math.floor(canvas.clientHeight * devicePixelRatio));
    if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
    }
}

try {
    if (!navigator.gpu)
        throw new Error('WebGPU is unavailable in this browser.');

    const runtime = await dotnet
        .withModuleConfig({ canvas, noExitRuntime: true })
        .withDiagnosticTracing(false)
        .create();

    runtime.setModuleImports('main.js', {
        host: {
            ready: () => {
                dismissLoader();
                console.log('HelloBrutal is drawing with WebGPU.');
            },
            status: (text) => setStatus(String(text)),
        },
    });

    resizeCanvas();
    const config = runtime.getConfig();
    const assemblyExports = await runtime.getAssemblyExports(config.mainAssemblyName);
    const loop = assemblyExports.FrameLoop;
    if (!loop?.Tick)
        throw new Error(`FrameLoop exports were missing. Exports: ${Object.keys(assemblyExports).join(', ')}`);

    setStatus('Runtime loaded. Starting Main…');
    await runtime.runMain();

    const onFrame = (timestamp) => {
        try {
            resizeCanvas();
            if (loop.Tick(timestamp, canvas.width, canvas.height))
                requestAnimationFrame(onFrame);
            else
                setStatus('HelloBrutal has closed.');
        } catch (error) {
            const message = error instanceof Error ? error.message : String(error);
            setStatus(message);
            console.error(error);
        }
    };

    requestAnimationFrame(onFrame);
} catch (error) {
    const message = error instanceof Error ? error.message : String(error);
    setStatus(message);
    console.error(error);
}
