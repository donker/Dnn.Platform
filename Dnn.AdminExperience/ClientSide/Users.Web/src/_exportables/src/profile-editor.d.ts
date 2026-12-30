declare module "localization" {
    const localization: { get(key: string): string };
    export default localization;
}

declare module "*.less";

declare module "utils" {
    const utilities: { notify(message: string, duration: number): void };
    export default utilities;
}

declare module "@dnnsoftware/dnn-react-common" {
    import { ComponentType, MouseEventHandler, ReactNode } from "react";
    export const Button: ComponentType<{ children: ReactNode; type: "primary" | "secondary" | "neutral" | "danger"; disabled?: boolean; onClick?: MouseEventHandler<HTMLButtonElement> }>;
}
