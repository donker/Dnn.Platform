declare module "localization" {
    const localization: { get(key: string): string };
    export default localization;
}

declare module "*.less";

declare module "@dnnsoftware/dnn-react-common" {
    import { ComponentType, ReactNode } from "react";
    export const Button: ComponentType<{ children: ReactNode; type: "primary" | "secondary" | "neutral" | "danger"; disabled?: boolean }>;
}
